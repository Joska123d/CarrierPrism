"""Line-framed IPC over this process's inherited anonymous pipes. No listener or script entry."""
import sys,json,time,threading,math,re
import carrier_app as core
from carrier_cdn import integration
import os
import device_reconnect as reconnect
from cs_operations import Workspace,ticket,WRITES,DEVICE,PREVIEWS,SettingsUnreadable,USBReadError
from privacy import export_text
from gui_backend import gui_message
from operation_dialog import ACTION_CODES
from gui_polish import confirmation_summary,display_text
from carrier_cdn.download_retry import FirmwareUnavailable,ReadStopped
from carrier_cdn.errors import public_firmware_failure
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
        self.transient=False
        self.phase='',0,0,''
        self.info={}
        self.queue=[]
        self.confirmed=False
        self.transfer_attempted=None
        self.selected_slots=frozenset()
        self.local_intent=None
        self.planned_action=''
        self.targets={}
        self.proposed={}
        self.foreign_targets=None
        self.servers={}
        self.refused=False
        self.observer=reconnect.Observer(self.reconnect)
        self.disconnect_unseen=False
    def reconnect(self,phase,remaining):
        if not self.confirmed or self.method not in WRITES:
            raise core.BuildError('Неизвестный этап операции.')
        if phase in ('down','boot','uncertain'):
            self.disconnect_unseen=phase=='uncertain'
        self.send('reconnect',phase=phase,label=reconnect.LABELS.get(phase,''),remaining=remaining)
    def send(self,kind,**data):
        self.write(dict(type=kind,id=self.id,**data))
    def meter(self,phase,done,total,label,force=False,**info):
        self.phase=phase,done,total,label
        self.info=info
        now=time.monotonic()
        if not force and not self.transient and now-self.last<.085:return
        self.transient=False
        self.last=now
        self.send('progress',phase=phase,done=done,total=total,label=label,bytes=self.amount,**info)
        self.flush()
    def _notice(self,label,*,retry=False):
        # A partial network read is not a new task. Keep the queue, package,
        # byte count and cancel policy until the complete range is accepted.
        phase,done,total,_=self.phase
        if not phase:return
        self.transient=True
        self.send('progress',phase='retry' if retry else phase,done=done,total=total,
                  label=label,bytes=self.amount,**self.info)
    def fragment(self,amount,length):
        if not 0<amount<length:return
        if length<1024:
            n=f'{amount} из {length} Б'
        else:
            n=f'{amount//1024 or "<1"} из {(length+1023)//1024} КБ'
        title=self.phase[3] or 'Архив Apple'
        self._notice(f'{title} · фрагмент {n}')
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
        msg=export_text(display_text(gui_message(text))).strip()
        if not msg:return
        msg=msg[:3000]
        self.send('log',text=msg)
        if self.method not in ('health','hello','journal','inventory','probe'):
            core.log('gui',message=msg)
        if self.method not in WRITES and self.phase[0] and ('Повтор ' in msg or 'Связь восстановлена' in msg):
            self._notice(msg.splitlines()[0][:160],retry=True)
        elif self.method in DEVICE and self.method not in WRITES:
            self.meter('read',0,0,msg.splitlines()[0][:130],force=True)
        elif self.method in WRITES and not self.pending and not self.observer.active:
            self.meter('operation',0,0,msg.splitlines()[0][:150],force=True)
        elif self.method in ('news','changes','catalog','versions') and self.phase[0] in ('catalog','versions'):
            self.meter(self.phase[0],0,0,msg.splitlines()[0][:130],force=True)
    def reply(self,code,decision):
        with self.lock:
            if not self.pending or self.answer.is_set() or self.pending!=code:return
            self.allowed=decision is True
            self.answer.set()

    def confirmation_targets(self, action):
        """Snapshot exactly what the user will see. Reject unrelated prompts."""
        from tools.read_phone_carrier_state import profile_name, profile_version, generic_profile
        expected = {'bind':'INSTALL','restore':'RESTORE','reset':'RESET','apply':self.planned_action}
        if action == 'RETRY' and self.confirmed and self.targets and self.method != 'reset':
            return self.targets.copy()
        foreign = action == 'FOREIGN' and self.method in ('bind','restore')
        if self.confirmed or not (foreign or action == expected.get(self.method)):
            raise core.BuildError('Назначение подтверждения изменилось. Составьте план заново.')
        source = self.proposed if self.method == 'apply' else self.ws.engine.confirm_targets
        # Active lines may be omitted only while preparing install/restore.
        # A reset or checked update must cover the entire explicit selection.
        if (not isinstance(source, dict) or not source or not self.selected_slots.issuperset(source)
                or self.method in ('reset','apply') and set(source)!=self.selected_slots
                or not {'kOne','kTwo'}.issuperset(source)):
            raise core.BuildError('В окне подтверждения изменился состав SIM. Обновите данные устройства.')
        result = {}
        for key,pair in source.items():
            # Install/restore/reset can carry one private display label. It
            # never participates in the identity and never crosses the pipe.
            if (not isinstance(pair, (list,tuple)) or len(pair) not in (2,3) or
                    self.method=='apply' and len(pair)!=2 or not all(isinstance(s,str) for s in pair)):
                raise core.BuildError('Для выбранной SIM нет точных данных о пакете.')
            name, version = pair[:2]
            if not (action=='RESET' and not name and not version):
                if generic_profile(name) or not profile_name('com.apple.'+name) or not (profile_version(version) or action=='RESET' and version=='0'):
                    raise core.BuildError('Не удалось подтвердить название и версию пакета. Обновите данные устройства.')
            result[key]=(name,version)
        if self.foreign_targets is not None and (foreign or self.foreign_targets!=result):
            raise core.BuildError('После предупреждения о регионе изменился план. Составьте его заново.')
        return result

    def ask(self,prompt,transcript,*,profile_keys=None,cache_target=None):
        if self.method not in WRITES and self.method not in ('delete','delete_profiles'):return False
        if type(prompt) is not str or prompt not in ACTION_CODES:
            raise core.BuildError('Неизвестный тип подтверждения. Операция остановлена.')
        action=prompt
        if (self.method=='delete')!=(action in ('DELETE_CACHE','CLEAR')):return False
        if (self.method=='delete_profiles')!=(action=='DELETE_PROFILES'):return False
        if bool(profile_keys)!=(action=='DELETE_PROFILES'):return False
        # A cache prompt is not a request about the phone. Bind it to the
        # exact on-disk release independently of the human-readable notice.
        identity=None
        if action in ('DELETE_CACHE','DELETE_PROFILES'):
            if (type(cache_target) is not dict or set(cache_target)!={'product','hardware','version','build'} or
                any(type(v) is not str or not 0<len(v)<=48 or not v.isprintable() for v in cache_target.values())):
                return False
            cache_target=cache_target.copy()
            identity=frozenset(cache_target.items())
        elif cache_target is not None:return False
        if self.method in ('delete','delete_profiles'):
            if self.local_intent!=(action,tuple(profile_keys or ()),identity):return False
            self.local_intent=None
        destinations=self.confirmation_targets(action) if self.method in WRITES else {}
        hosts=getattr(self.ws.engine,"confirm_servers",None) or self.servers
        if not isinstance(hosts,dict) or action not in ("INSTALL","RESTORE","UPDATE","ROLLBACK"):
            hosts={}
        until=time.monotonic()+300
        with self.lock:
            if self.pending or self.stopped() or self.refused:return False
            self.pending=ticket()
            self.allowed=False
            self.answer.clear()
        accepted=False
        try:
            # All named write dialogs use the validated action and targets. Never
            # ask a Windows user to type a console command into a button dialog.
            caption='' if self.method in WRITES else export_text(prompt)[:900]
            transcript=display_text(transcript)
            self.send('confirm',nonce=self.pending,kindName=action,prompt=caption,
                      profileKeys=list(profile_keys or ()),cacheTarget=cache_target,
                      summary=export_text(confirmation_summary(transcript))[:8000],details=export_text(transcript)[-12000:],
                      servers={k:hosts[k] for k in destinations if k in ('kOne','kTwo') and k in hosts},
                      targets={k:list(v[:2]) for k,v in destinations.items() if k in ('kOne','kTwo')})
            while not self.answer.wait(1.0):
                if self.stopped() or time.monotonic()>=until:return False
                if self.method in WRITES and not self.ws.check_connected():
                    raise core.BuildError('Подключение изменилось. Подтверждение аннулировано.')
            if not self.allowed or self.stopped() or time.monotonic()>=until:return False
            if self.method in WRITES and not self.ws.check_connected():
                raise core.BuildError('Подключение изменилось. Подтверждение аннулировано.')
            # The parent can close while the last USB probe is in flight.
            if self.stopped() or time.monotonic()>=until:return False
            if action=='FOREIGN':
                self.foreign_targets=destinations
            if action in ('INSTALL','RESET','RESTORE','UPDATE','ROLLBACK'):
                self.targets=destinations
                self.planned_action=action
            if action in ('INSTALL','RESET','RESTORE','RETRY','UPDATE','ROLLBACK'):self.confirmed=True
            accepted=True
            return True
        finally:
            with self.lock:
                self.pending=''
                self.allowed=False
                if not accepted:self.refused=True
    def cancel(self):
        if self.method in WRITES:
            # Stop only the post-restart observation. Never cancel a transfer.
            self.observer.cancel()
            return
        if self.method not in DEVICE and self.method not in ('catalog','disk','download','compare_original','originals','archive_check','archive_import','versions','news','changes'):return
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
    def return_interrupted(self):
        # A guard failed before sending to this slot. A different SIM may
        # already have been written. Never report a complete installation.
        slot = self.observer.return_slot
        reason = f'{slot} · не удалось подтвердить пакет для возврата.'
        if self.transfer_attempted is False:
            return dict(success=False,code='not-sent',
                        message=f'{reason} Пакеты на устройство не отправлялись. Проверьте папку Data и заново прочитайте устройство.')
        note=(f'{reason} Для этой SIM пакет не отправлен. На другой SIM профиль уже мог измениться. '
              'Сохраните папку Data. Нажмите «Прочитать по USB» и сверьте обе SIM до следующей установки.')
        if self.observer.local_slots:
            note+=' Не удалось сохранить все данные о выполненной операции на ПК.'
        core.log('gui',message=note)
        return dict(success=True,renew=self.observer.retire,
                    data=dict(status='unconfirmed',message=note,returnIssue=True,localIssue=bool(self.observer.local_slots)))

    def lost_local_receipt(self):
        # A later read timeout is not evidence that the earlier local
        # receipt was saved, or that the phone responded after restart.
        self.ws.observation=None
        self.ws.forget()
        lines=', '.join(sorted(self.observer.local_slots))
        note=(f'{lines} · не удалось подтвердить сохранение всех данных на ПК. '
              'Результат не подтверждён. Проверьте доступ к папке Data и свободное место. Сохраните папку целиком. '
              'Нажмите «Прочитать по USB» и проверьте каждую SIM. Не отправляйте пакет повторно.')
        core.log('gui',message=note)
        return dict(success=True,renew=self.observer.retire,
                    data=dict(status='unconfirmed',message=note,localIssue=True))

    def recheck_message(self,reason):
        diff = 'Название или версия профиля отличается.'
        if reason == 'unconfirmed' and self.observer.local_slots:
            affected = ', '.join(sorted(self.observer.local_slots))
            mismatch = ' '+diff+' '+self.observer.detail if self.observer.last=='version' else ''
            return (f'Устройство ответило. Для {affected} не удалось подтвердить сохранение всех данных на ПК.'+
                    mismatch+' Проверьте доступ к папке Data и свободное место. Сохраните папку целиком. '
                    'Нажмите «Прочитать по USB» и проверьте каждую SIM. Не отправляйте пакет повторно.')
        note={'stopped':'Вы остановили ожидание.',
              'timeout':'Устройство не ответило вовремя.',
              'identity':'Не удалось определить исходное устройство.'}.get(
                  reason,'Автоматическая проверка завершена.')
        if reason=='unconfirmed':
            note={'lines':reconnect.incomplete_notice(self.observer.detail) or 'Не удалось подтвердить изменения для всех выбранных SIM.',
                  'version':self.observer.detail or diff,
                  'locked':'Устройство осталось заблокированным.',
                  'absent':'Устройство пока не вернулось по USB.',
                  'retry':'Соединение по USB не восстановилось.'}.get(
                      self.observer.last,'Не удалось подтвердить результат после перезагрузки.')
            if self.disconnect_unseen:
                note='Отключение по USB не замечено. Перезагрузка не подтверждена. '+note
        hint={'other':'Подключите исходное устройство и проверьте версию системы.',
              'lines':'Оставьте кабель подключённым и дождитесь регистрации в сети.',
              'version':'Оставьте кабель подключённым.',
              'multiple':'Оставьте один кабель с исходным устройством.',
              'locked':'Разблокируйте устройство кодом и при необходимости подтвердите доверие.'}.get(
                  self.observer.last,'Дождитесь включения устройства и разблокируйте его кодом.')
        if self.method=='reset':
            return (note+' Сброс не подтверждён. Одно название профиля не доказывает снятие привязки. '
                    'Нужны запись в журнале iPhone и проверка SIM после перезагрузки. '+
                    hint+' Нажмите «Прочитать по USB». До сверки не повторяйте сброс и не отправляйте другие пакеты.')
        return (note+' Команда уже отправлена. Изменения могли вступить в силу. '+
                hint+' Нажмите «Прочитать по USB». До сверки не отправляйте пакет повторно.')
    def execute(self,args):
        answer=self._execute(args)
        # Keep a confirmed observation ticket usable. Never retry a transfer
        # on account of failed local bookkeeping or expose the OS error.
        if self.method in WRITES and self.observer.receipt_issue:
            payload=answer.get('data') if answer.get('success') else answer
            if isinstance(payload,dict):
                if payload is not answer:
                    payload['receiptIssue']=True
                text='Не удалось сохранить один из этапов операции в квитанции на ПК.'
                payload['message']=(payload.get('message','')+' '+text).strip()
        return answer

    def _execute(self,args):
        try:
            with self.ws.engine.callbacks(self.log,self.ask), reconnect.monitor(
                    self.observer if self.method in WRITES else None):
                data=self.ws.execute(self.method,args,self)
            self.flush()
            if self.observer.declined:return self.decline()
            if self.observer.return_slot:return self.return_interrupted()
            if self.observer.used and data.get('status')=='unconfirmed':
                data['message']=self.recheck_message('unconfirmed')
                if self.observer.local_slots:
                    data['localIssue']=True
                elif self.method=='reset' and self.observer.last=='version':
                    # The last read found a different profile. Do not infer this
                    # from a previous progress frame or a message translation.
                    data['profileMismatch']=True
                core.log('gui',message=data['message'])
            return dict(success=True,data=data)
        except reconnect.WaitEnded as exc:
            self.flush()
            if str(exc)=='denied' or self.observer.declined:return self.decline()
            self.ws.observation=None
            self.ws.forget()
            if self.observer.return_slot:return self.return_interrupted()
            if self.observer.local_slots and self.transfer_attempted is True:return self.lost_local_receipt()
            message=self.recheck_message(str(exc))
            core.log('gui',message=message)
            return dict(success=True,renew=self.observer.retire,
                        data=dict(status='unconfirmed',message=message))
        except ReadStopped:
            if self.method in WRITES:
                # This is an interrupted internal read, not a refusal at the
                # confirmation dialog. A previous SIM may already have changed.
                self.ws.observation=None
                self.ws.forget()
                if self.observer.declined:return self.decline()
                if self.observer.return_slot:return self.return_interrupted()
                if self.observer.local_slots and self.transfer_attempted is True:return self.lost_local_receipt()
                if self.transfer_attempted is False:
                    return dict(success=False,code='not-sent',
                                message='Проверка прервана. На устройство ничего не отправлено. Повторите чтение по USB.')
                return dict(success=False,code='unknown',renew=self.observer.retire,
                            message='Чтение прервано. Результат не подтверждён. Сохраните папку Data. '
                                    'Не повторяйте отправку. Нажмите «Прочитать по USB» и проверьте каждую SIM.')
            if self.method in PREVIEWS:
                self.ws.pending=None
                return dict(success=False,code='cancelled',message='Проверка отменена. На устройство ничего не отправлено.')
            if self.method=='read':
                self.ws.forget()
                return dict(success=False,code='cancelled',message='Чтение устройства по USB отменено.')
            return dict(success=False,code='cancelled',message='Отменено. Ранее сохранённые пакеты остаются в кеше.')
        except BaseException as exc:
            self.flush()
            if self.method in DEVICE and (self.observer.declined or reconnect.trust_declined(exc)):
                if self.confirmed:return self.decline()
                # No command was authorized. Keep the error typed across wrappers.
                self.ws.forget()
                return dict(success=False,code='UserDeniedPairingError',
                            message='На устройстве выбрано «Не доверять». Автоматическое чтение остановлено.')
            if self.confirmed and self.method in WRITES:
                if self.observer.return_slot:
                    self.ws.observation=None
                    self.ws.forget()
                    return self.return_interrupted()
                if self.observer.local_slots and self.transfer_attempted is True:return self.lost_local_receipt()
            if self.method=='read' or self.method in PREVIEWS:
                status=reconnect.usb_topology(exc)
                if self.method=='read' or status:self.ws.forget()
                if status:
                    return dict(success=False,code=status,message={
                        'absent':'Устройство не найдено по USB. Проверьте подключение и повторите чтение.',
                        'other':'Подключено другое устройство. Подключите исходное устройство и повторите чтение.',
                        'multiple':'Подключено несколько устройств по USB. Оставьте одно и повторите чтение.',
                    }[status])
            code=exc.code if isinstance(exc,USBReadError) else type(exc).__name__
            source_op=self.method in ('catalog','download','compare_original','originals','archive_check','archive_import','news','changes','versions')
            failure=public_firmware_failure(exc) if source_op or isinstance(exc,FirmwareUnavailable) else None
            if failure is not None:code=failure.public_code
            problem=source_problem(exc) if source_op else ''
            if problem:msg=problem
            elif isinstance(exc,(FirmwareUnavailable,SettingsUnreadable)):msg=str(exc)
            elif isinstance(exc,TimeoutError) and self.method in DEVICE:
                msg='Устройство не ответило вовремя. Проверьте кабель и разблокируйте устройство кодом.'
            elif isinstance(exc,(NetworkError,TimeoutError)):
                msg='Не удалось связаться с сервером Apple. Проверьте подключение и повторите.'
            else:msg=core.explain_error(exc)
            msg=export_text(display_text(gui_message(msg)))[:1700] or 'Не удалось завершить операцию.'
            if self.confirmed and self.method in WRITES:
                if self.transfer_attempted is False:
                    code='not-sent'
                    msg='Проверка остановлена. Пакеты на устройство не отправлялись. '+msg
                else:
                    code='unknown'
                    msg='Результат не подтверждён. Проверьте состояние устройства и журнал, прежде чем продолжить. '+msg
            if self.method not in ('health','probe','journal','hello'):
                core.log('gui_error',operation=self.method,error=msg)
            return dict(success=False,code=code,message=msg)

REQUEST_LIMIT=1024*1024


def _object(pairs):
    value=dict(pairs)
    if len(value)!=len(pairs):
        raise ValueError('Duplicate request field')
    return value


def _number(text):
    number=float(text)
    if not math.isfinite(number):
        raise ValueError('Non-finite request value')
    return number


def _wire_values(value,depth=0):
    # Match the writer's MaxDepth. JSON escapes can introduce unpaired
    # surrogates or NUL even when the stream itself is valid UTF-8.
    if isinstance(value,str):
        if '\0' in value:raise ValueError('NUL in request')
        if not value.isascii():value.encode('utf-8')
    elif isinstance(value,(list,dict)):
        if depth>=40:raise ValueError('Request nesting limit')
        if isinstance(value,dict):
            for name,item in value.items():
                _wire_values(name,depth+1)
                _wire_values(item,depth+1)
        else:
            for item in value:_wire_values(item,depth+1)


def requests(stream):
    """Dispatch only complete UTF-8 messages. Never execute a partial last line."""
    previous=0
    while True:
        line=stream.readline(REQUEST_LIMIT+1)
        if not line:return
        if len(line)>REQUEST_LIMIT or not line.endswith(b'\n'):
            raise ValueError('Invalid request boundary')
        data=json.loads(line.decode('utf-8'),object_pairs_hook=_object,
                        parse_constant=_number,parse_float=_number)
        if type(data) is not dict or set(data)-{'id','method','args','offline'}:
            raise ValueError('Invalid request envelope')
        if 'offline' in data and type(data['offline']) is not bool:
            raise ValueError('Invalid network policy')
        key=data.get('id')
        method=data.get('method')
        args=data.get('args',{})
        if type(key) is not int or not 1<=key<2**63 or type(args) is not dict or type(method) is not str:
            raise ValueError('Invalid request fields')
        _wire_values(data)
        if method=='answer':
            nonce=args.get('nonce')
            if (set(args)!={'nonce','approved'} or type(args['approved']) is not bool
                    or type(nonce) is not str or not re.fullmatch('[a-f0-9]{36}',nonce)):
                raise ValueError('Invalid confirmation response')
        elif method=='stop':
            if args:raise ValueError('Invalid cancellation')
        else:
            if not re.fullmatch('[a-z][a-z_]{0,47}',method):raise ValueError('Invalid method name')
            if key<=previous:raise ValueError('Request out of order')
            previous=key
        yield key,method,args,data.get('offline')


def failed_result(method):
    """Last resort when the ordinary error or result cannot be represented."""
    if method in WRITES:
        code='unknown'
        message='Не удалось подтвердить результат. Прочитайте устройство заново и проверьте каждую SIM до повторной отправки.'
    elif method in ('delete','delete_profiles'):
        code='storage'
        message='Результат удаления неизвестен. Сначала обновите хранилище.'
    else:
        code='format'
        message='Не удалось получить результат. Повторите проверку в новом сеансе.'
    return dict(success=False,code=code,message=message,renew=True)


def run():
    output=sys.stdout
    sys.stdout=sys.stderr
    if not output or not sys.stdin:return
    output.reconfigure(encoding='utf-8',newline='\n',errors='strict')
    # A launcher restriction always wins over a per-command preference.
    # Legacy clients omit the bit and retain the last accepted mode.
    locked_offline=os.environ.get('CARRIER_CDN_OFFLINE')=='1'
    ws=Workspace(files_only=sys.argv[1:]!=['device'])
    writing=threading.Lock()
    lock=threading.Lock()
    active=None
    files=None
    thread=None
    if ws.files_only:
        # A file-only session can scan many catalogues in a row. Reuse its
        # worker, but never inherit a previous download, path or TLS context.
        from concurrent.futures import ThreadPoolExecutor
        from contextvars import Context
        files=ThreadPoolExecutor(max_workers=1,thread_name_prefix='FileAdapter')
    def send(data):
        line=json.dumps(data,ensure_ascii=False,separators=(',',':'),allow_nan=False)
        with writing:
            output.write(line+'\n')
            output.flush()
    def worker(req,args):
        nonlocal active
        # A secondary error (e.g. unavailable log) must not leave the pipe
        # waiting indefinitely or turn a lost receipt into a safe retry.
        try:
            answer=req.execute(args)
        except BaseException:
            answer=failed_result(req.method)
        with lock:
            active=None
            try:
                try:req.send('final',**answer)
                except (TypeError,ValueError,RecursionError,OverflowError):
                    req.send('final',**failed_result(req.method))
            except OSError:
                # The parent has already closed its end of the pipe.
                pass
    try:
        for key,method,args,offline in requests(sys.stdin.buffer):
            with lock:
                if method in ('answer','stop'):
                    if active and active.id==key:
                        if method=='answer':active.reply(args.get('nonce',''),args.get('approved'))
                        else:active.cancel()
                    continue
                if active is not None:
                    send(dict(id=key,type='final',success=False,code='busy',message='Дождитесь окончания операции.'))
                    continue
                # A stop, confirmation or rejected concurrent request cannot
                # change policy in the middle of a download or a USB action.
                if offline is not None:
                    integration.set_worker_offline(locked_offline or offline)
                active=Request(key,method,ws,send)
                if files is not None:
                    files.submit(Context().run,worker,active,args)
                else:
                    thread=threading.Thread(target=worker,args=(active,args),name='DeviceAdapter',daemon=False)
                    thread.start()
    except (OSError,ValueError,TypeError,RecursionError):pass
    finally:
        with lock:
            pending=active
            if pending:
                pending.observer.cancel()
                pending.stop.set()
                pending.reply(pending.pending,False)
        if files is not None:
            files.shutdown(wait=True)
        elif thread is not None and thread.ident is not None:
            thread.join()
