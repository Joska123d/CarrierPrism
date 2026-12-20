"""Line-framed IPC over this process's inherited anonymous pipes. No listener or script entry."""
import sys,json,time,os,re,threading,traceback
import carrier_app as core
import device_reconnect as reconnect
from cs_operations import Workspace,ticket,WRITES,DEVICE,SettingsUnreadable,USBReadError
from privacy import export_text
from gui_backend import gui_message
from gui_polish import confirmation_summary
from carrier_cdn.download_retry import FirmwareUnavailable,ReadStopped
from carrier_cdn.errors import NetworkError
from cs_status import source_problem

class Request:
    def __init__(self,id_,method,ws,send):
        self.id,self.method,self.ws,self.write=id_,method,ws,send
        self.stop=threading.Event()
        self.stopped=self.stop.is_set
        self.answer=threading.Event()
        self.allowed=False
        self.pending=''
        self.lock=threading.Lock()
        self.amount=0
        self.last=0.0
        self.phase='',0,0,''
        self.info={}
        self.queue=[]
        self.confirmed=False
        self.targets={}
        self.proposed={}
        self.servers={}
        self.refused=False
        self.observer=reconnect.Observer(self.reconnect)
    def reconnect(self,phase,remaining):
        if not self.confirmed or self.method not in WRITES:
            raise core.BuildError('Неизвестный этап операции.')
        self.send('reconnect',phase=phase,label=reconnect.LABELS.get(phase,''),remaining=remaining)
    def send(self,kind,**data):
        self.write(dict(type=kind,id=self.id,**data))
    def meter(self,phase,done,total,label,force=False,**info):
        self.phase=phase,done,total,label
        self.info=info
        now=time.monotonic()
        if not force and now-self.last<.085:return
        self.last=now
        self.send('progress',phase=phase,done=done,total=total,label=label,bytes=self.amount,**info)
        self.flush()
    def received(self,n):
        if n>0:
            self.amount+=n
            self.meter(*self.phase,**self.info)
    def item(self,item):
        self.queue.append({k:item[k] for k in ('key','state')})
        if len(self.queue)>=18:self.flush()
    def flush(self):
        if self.queue:
            self.send('items',items=self.queue)
            self.queue=[]
    def log(self,text):
        msg=export_text(gui_message(text)).strip()
        if not msg:return
        msg=msg[:3000]
        self.send('log',text=msg)
        if self.method not in ('health','hello','journal','inventory','probe'):
            core.log('gui',message=msg)
        if self.method in DEVICE and self.method not in WRITES:
            self.meter('read',0,0,msg.splitlines()[0][:130],force=True)
        elif self.method in WRITES and not self.pending and not self.observer.active:
            self.meter('operation',0,0,msg.splitlines()[0][:150],force=True)
        elif self.method in ('news','changes','catalog','versions') and self.phase[0] in ('catalog','versions'):
            self.meter(self.phase[0],0,0,msg.splitlines()[0][:130],force=True)
        elif 'Повтор ' in msg or 'Связь восстановлена' in msg:
            self.meter('retry',*self.phase[1:3],msg,force=True,**self.info)
    def reply(self,code,decision):
        with self.lock:
            if not self.pending or self.answer.is_set() or self.pending!=code:return
            self.allowed=decision is True
            self.answer.set()
    def ask(self,prompt,transcript):
        if self.method not in WRITES and self.method!='delete':return False
        options=('FOREIGN','INSTALL','RESET','RESTORE','YES','RETRY','CLEAR','DELETE_CACHE','UPDATE','ROLLBACK')
        what=[q for q in options if re.search(r'(?<![A-Z_])'+q+r'(?![A-Z_])',prompt)]
        if len(what)!=1:raise core.BuildError('Неизвестный тип подтверждения. Операция остановлена.')
        action=what[0]
        if (self.method=='delete')!=(action in ('DELETE_CACHE','CLEAR')):return False
        destinations=self.ws.engine.confirm_targets or self.proposed or {}
        hosts=getattr(self.ws.engine,"confirm_servers",None) or self.servers
        if not isinstance(hosts,dict) or action not in ("INSTALL","RESTORE","UPDATE","ROLLBACK"):
            hosts={}
        with self.lock:
            self.pending=ticket()
            self.allowed=False
            self.answer.clear()
        self.send('confirm',nonce=self.pending,kindName=action,prompt=export_text(prompt)[:900],
                  summary=export_text(confirmation_summary(transcript))[:8000],details=export_text(transcript)[-12000:],
                  servers={k:hosts[k] for k in destinations if k in ('kOne','kTwo') and k in hosts},
                  targets={k:list(v[:2]) for k,v in destinations.items() if k in ('kOne','kTwo')})
        until=time.monotonic()+300
        try:
            while not self.answer.wait(1.0):
                if self.stopped() or time.monotonic()>=until:
                    self.refused=True
                    return False
                if self.method in WRITES and not self.ws.check_connected():
                    raise core.BuildError('Подключение изменилось. Подтверждение аннулировано.')
            if not self.allowed or self.stopped():
                self.refused=True
                return False
            if self.method in WRITES and not self.ws.check_connected():
                raise core.BuildError('Подключение изменилось. Подтверждение аннулировано.')
            if action in ('INSTALL','RESET','RESTORE','UPDATE','ROLLBACK'):
                self.targets={k:tuple(v[:2]) for k,v in destinations.items()}
            if action in ('INSTALL','RESET','RESTORE','RETRY','UPDATE','ROLLBACK'):self.confirmed=True
            return True
        finally:
            with self.lock:self.pending=''
    def cancel(self):
        if self.method in WRITES:
            # Stop only the post-restart observation. Never cancel a transfer.
            self.observer.cancel()
            return
        if self.method not in ('read','catalog','disk','download','compare_original','originals','archive_check','archive_import','versions','news','changes'):return
        if not self.stopped():
            self.stop.set()
            core.log('gui',message='Запрошена остановка загрузки или проверки.')
    def decline(self):
        # A refusal is terminal for this request, including between SIMs.
        # Do not retry pairing, send again, or infer whether a write happened.
        self.ws.observation=None
        self.ws.forget()
        note=('На устройстве выбрано «Не доверять». Автоматическое чтение остановлено. '
              'Результат не подтверждён. Не повторяйте отправку до проверки. '
              'Если захотите проверить, подключите устройство заново и нажмите «Прочитать по USB».')
        core.log('gui',message=note)
        return dict(success=True,renew=self.observer.retire,
                    data=dict(status='unconfirmed',message=note,trustDenied=True))
    def recheck_message(self,reason):
        note={'stopped':'Вы остановили ожидание.',
              'timeout':'Устройство не ответило вовремя.',
              'identity':'Не удалось определить исходное устройство.'}.get(
                  reason,'Автоматическая проверка завершена.')
        if reason=='unconfirmed':
            note={'lines':'Не удалось подтвердить изменения для всех выбранных SIM.',
                  'version':('Версия профиля не совпала. '+self.observer.detail).strip(),
                  'locked':'Устройство осталось заблокированным.',
                  'absent':'Устройство пока не вернулось по USB.',
                  'retry':'Соединение по USB не восстановилось.'}.get(
                      self.observer.last,'Не удалось подтвердить результат после перезагрузки.')
        hint={'other':'Подключите исходное устройство и проверьте версию системы.',
              'multiple':'Оставьте один кабель с исходным устройством.',
              'locked':'Разблокируйте устройство кодом и при необходимости подтвердите доверие.'}.get(
                  self.observer.last,'Дождитесь включения устройства и разблокируйте его кодом.')
        return (note+' Команда уже отправлена. Изменения могли вступить в силу. '+
                hint+' Нажмите «Прочитать по USB». До сверки не отправляйте пакет повторно.')
    def execute(self,args):
        try:
            with self.ws.engine.callbacks(self.log,self.ask), reconnect.monitor(
                    self.observer if self.method in WRITES else None):
                data=self.ws.execute(self.method,args,self)
            self.flush()
            if self.observer.declined:return self.decline()
            if self.observer.used and data.get('status')=='unconfirmed':
                data['message']=self.recheck_message('unconfirmed')
                core.log('gui',message=data['message'])
            return dict(success=True,data=data)
        except reconnect.WaitEnded as exc:
            self.flush()
            if str(exc)=='denied' or self.observer.declined:return self.decline()
            self.ws.observation=None
            self.ws.forget()
            message=self.recheck_message(str(exc))
            core.log('gui',message=message)
            return dict(success=True,renew=self.observer.retire,
                        data=dict(status='unconfirmed',message=message))
        except ReadStopped:
            if self.method=='read':
                self.ws.forget()
                return dict(success=False,code='cancelled',message='Чтение устройства по USB отменено.')
            return dict(success=False,code='cancelled',message='Отменено. Ранее сохранённые пакеты остаются в кеше.')
        except BaseException as exc:
            self.flush()
            if self.method=='read':self.ws.forget()
            if self.method in WRITES and (self.observer.declined or reconnect.trust_declined(exc)):
                if self.confirmed:return self.decline()
                # No command was authorized. Keep the error typed across wrappers.
                self.ws.forget()
                return dict(success=False,code='UserDeniedPairingError',
                            message='На устройстве выбрано «Не доверять». Автоматическое чтение остановлено.')
            code=exc.code if isinstance(exc,USBReadError) else type(exc).__name__
            problem=source_problem(exc) if self.method in ('catalog','download','compare_original','originals','archive_check','archive_import','news','changes','versions') else ''
            if problem:msg=problem
            elif isinstance(exc,(FirmwareUnavailable,SettingsUnreadable)):msg=str(exc)
            elif isinstance(exc,TimeoutError) and self.method in DEVICE:
                msg='Устройство не ответило вовремя. Проверьте кабель и разблокируйте устройство кодом.'
            elif isinstance(exc,(NetworkError,TimeoutError)):
                msg='Не удалось связаться с сервером Apple. Проверьте подключение и повторите.'
            else:msg=core.explain_error(exc)
            msg=export_text(gui_message(msg))[:1700] or 'Не удалось завершить операцию.'
            if self.confirmed and self.method in WRITES:
                code='unknown'
                msg='Результат не подтверждён. Проверьте состояние устройства и журнал, прежде чем продолжить. '+msg
            if self.method not in ('health','probe','journal','hello'):
                core.log('gui_error',operation=self.method,error=msg)
            return dict(success=False,code=code,message=msg)

def run():
    output=sys.stdout
    sys.stdout=sys.stderr
    if not output or not sys.stdin:return
    output.reconfigure(encoding='utf-8',newline='\n',errors='strict')
    sys.stdin.reconfigure(encoding='utf-8',errors='strict')
    ws=Workspace(files_only=sys.argv[1:]!=['device'])
    writing=threading.Lock()
    lock=threading.Lock()
    active=None
    def send(data):
        line=json.dumps(data,ensure_ascii=False,separators=(',',':'),allow_nan=False)
        with writing:
            output.write(line+'\n')
            output.flush()
    def worker(req,args):
        nonlocal active
        try:
            answer=req.execute(args)
            with lock:
                active=None
                try:req.send('final',**answer)
                except (TypeError,ValueError):
                    req.send('final',success=False,code='format',message='Не удалось разобрать результат. Проверьте журнал.')
        except (BrokenPipeError,OSError):pass
    try:
        for line in sys.stdin:
            if not line.strip():continue
            if len(line)>1024*1024:break
            data=json.loads(line)
            if type(data) is not dict or type(data.get('id')) is not int:break
            method=data.get('method')
            args=data.get('args',{})
            if type(args) is not dict or type(method) is not str:break
            with lock:
                if method in ('answer','stop'):
                    if active and active.id==data['id']:
                        if method=='answer':active.reply(args.get('nonce',''),args.get('approved'))
                        else:active.cancel()
                    continue
                if active is not None:
                    send(dict(id=data['id'],type='final',success=False,code='busy',message='Дождитесь окончания операции.'))
                    continue
                active=Request(data['id'],method,ws,send)
                thread=threading.Thread(target=worker,args=(active,args),name='DeviceAdapter',daemon=False)
                thread.start()
    except (OSError,ValueError,TypeError):pass
    finally:
        with lock:
            pending=active
            if pending:
                pending.observer.cancel()
                pending.stop.set()
                pending.reply(pending.pending,False)
        if pending:thread.join()
