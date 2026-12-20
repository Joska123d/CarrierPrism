"""Permit only checked operations with explicit, single-use selections."""
import json,re,os
import carrier_app as core
from carrier_cdn.tablets import supported_product
from gui_backend import Engine,identity,operation_outcome,gui_message
from gui_polish import read_usb_ids,read_settings,write_settings,migrate_settings
from privacy import export_text,saved_tail
from device_art import model_name
from cs_packages import require,public_id,device_view,download,catalog,target
from cs_verification import FollowUp,histories,device_session
from cs_releases import bulletin,changes,version_choice,cached_versions
from carrier_cdn.download_retry import firmware_download,ReadStopped
from carrier_cdn.ipsw import observe_ranges

WRITES=frozenset({'bind','restore','reset','apply'})
DEVICE=WRITES|{'read','updates','rollback'}
SLOTS=('kOne','kTwo')
def ticket():return os.urandom(18).hex()

def slots(args):
    chosen=args.get('slots')
    require(type(chosen) is list and 0<len(chosen)<=2 and all(s in SLOTS for s in chosen)
            and len(set(chosen))==len(chosen),'Укажите, какие SIM нужно изменить.')
    return chosen

class USBReadError(core.BuildError):
    """Keep the disconnected, busy and service states separate from pairing."""
    def __init__(self,state):
        help_text={
            'multiple':'Оставьте одно подключённое устройство.',
            'service':'Недоступна служба Apple Mobile Device. Установите Apple Devices или iTunes.',
            'busy':'Подключение по USB занято. Освободите USB и подключите устройство снова.',
            'empty':'Устройство не найдено. Подключите iPhone или iPad по USB.'}
        self.code=state if state in help_text else 'busy'
        super().__init__(help_text[self.code])


class SettingsUnreadable(ValueError):
    """Report a safe recovery action without exposing parser errors or overwriting data."""

def preferences():
    p=core.state_root()/'gui-settings.json'
    if not p.exists():return {},p
    try:
        saved=read_settings(p)
        if not isinstance(saved,dict):
            raise ValueError('settings root')
        # json.loads accepts non-finite numbers and lone UTF-16 surrogates.
        # Neither can be safely round-tripped between the two runtimes.
        json.dumps(saved,ensure_ascii=False,allow_nan=False).encode('utf-8')
        data,_=migrate_settings(saved)
    except (ValueError,TypeError,RecursionError) as exc:
        raise SettingsUnreadable(
            'Не удаётся прочитать gui-settings.json. Файл оставлен без изменений. '
            'Как восстановить настройки, описано в README.txt.') from exc
    return data,p

def options(data):
    theme=data.get('theme')
    saved=data.get('starred_profiles') or []
    return dict(autoCheck=data.get('ios_auto') is not False,preview=data.get('ios_rc') is True,betas=data.get('ios_betas') is True,
                autoPackages=data.get('ios_packages') is not False,
                watchProduct=data.get('ios_model','') if supported_product(data.get('ios_model')) else '',
                theme=theme if theme in ('light','dark','system') else 'system',
                compact=data.get('compact_rows') is True,conserve=data.get('memory_saver') is True,animations=data.get('motion_enabled') is not False,
                favorites=[x for x in saved if type(x) is str and 0<len(x)<=160 and x.isprintable()][:2000] if type(saved) is list else [])

def save_options(args):
    old,p=preferences()
    theme=args.get('theme')
    starred=args.get('favorites')
    require(theme in ('light','dark','system') and type(starred) is list and len(starred)<=2000 and
            all(isinstance(s,str) and 0<len(s)<=160 and s.isprintable() for s in starred),'Настройки не сохранены.')
    old.update(theme=theme,settings_schema=2,compact_rows=args.get('compact') is True,
               motion_enabled=args.get('animations') is not False,memory_saver=args.get('conserve',old.get('memory_saver')) is True,
               ios_auto=args.get('autoCheck') is not False,ios_rc=args.get('preview') is True,ios_betas=args.get('betas',old.get('ios_betas')) is True,
               ios_packages=args.get('autoPackages',old.get('ios_packages',True)) is True,
               ios_model=args.get('watchProduct','') if supported_product(args.get('watchProduct')) else '',
               starred_profiles=sorted(set(starred)))
    write_settings(p,old)
    return options(old)

def safe_log():
    text=saved_tail(core.log_path())
    result=[]
    for line in text.split('\n')[-900:]:
        try:item=json.loads(line)
        except (ValueError,RecursionError):item=None
        if not isinstance(item,dict):continue
        event=str(item.get('event') or '')
        msg=item.get('message') or item.get('error')
        if not msg:continue
        stamp=item.get('time')
        if not isinstance(stamp,str) or not re.fullmatch(
                r'(?:[0-9]{4}-[0-9]{2}-[0-9]{2}[T ])?[0-9]{2}:[0-9]{2}:[0-9]{2}'
                r'(?:\.[0-9]{1,6})?(?:Z|[+-][0-9]{2}:[0-9]{2})?',stamp):
            stamp=''
        result.append(dict(time=stamp,text=export_text(msg)[:1800],
                           kind='error' if item.get('error') or 'error' in event else 'info'))
    return result

class Workspace:
    def __init__(self,files_only=False,engine=None):
        self.engine=engine or Engine()
        self.files_only=files_only
        self.observation=None
        self.devices=()
        self.connection=''
        self.view_stamp=None
        self.view_key=''
        self.handle=''
        self.selection={}
        self.pending=None
        self.plan_identity=None
        self.verified=False

    def forget(self,keep_context=False):
        if not keep_context:
            self.view_stamp=None
            self.view_key=''
        self.handle=''
        self.selection={}
        self.pending=None
        self.plan_identity=None
        self.verified=False
        self.engine.snapshot=None
        self.engine.rows=[]
        self.engine.dynamic_rows=[]
        self.engine.last_read_usb_id=None

    def check_connected(self):
        return not self.files_only and self.devices and len(self.devices)==1 and self.devices==read_usb_ids()

    def usb(self):
        require(not self.files_only,'В этом сеансе USB отключён.')
        try:ids=read_usb_ids()
        except BaseException as exc:
            self.forget()
            self.devices=()
            driver=type(exc).__name__ in ('ConnectionFailedToUsbmuxdError','ConnectionRefusedError','FileNotFoundError')
            return dict(count=0,state='service' if driver else 'busy',session='')
        if ids!=self.devices:
            self.forget()
            self.devices=ids
            self.connection=ticket()
        return dict(count=len(ids),state='one' if len(ids)==1 else 'multiple' if ids else 'empty',session=self.connection)

    def intro(self,include_versions=False):
        error=''
        try:data=options(preferences()[0])
        except (OSError,ValueError,TypeError):
            data=options({})
            error='Настройки недоступны. Используются системные параметры. Проверьте gui-settings.json в папке Data.'
        models=list(self.engine.device_models())
        answer=dict(models=[dict(product=p,hardware=h,name=model_name(p)) for p,h in models],
                    settings=data,warning=error,apn=core.APN_HELP_RU)
        if include_versions:answer['versionLists']=cached_versions(dict(models))
        return answer

    def read(self,req):
        observation,self.observation=self.observation,None
        connection=self.usb()
        if connection['state']!='one':
            raise USBReadError(connection['state'])
        old_handle,old_identity=self.handle,self.plan_identity
        self.forget(keep_context=True)
        with firmware_download(req.stopped,req.log), observe_ranges(req.received):
            view=self.engine.refresh()
            if req.stopped():raise ReadStopped('Чтение отменено до загрузки каталога.')
        require(self.engine.last_read_usb_id==self.devices[0] and self.check_connected(),
                'Подключение изменилось. Повторите чтение устройства.')
        data=device_view(self.engine,view)
        histories(self.engine,data['lines'])
        if observation:data['observation']=observation.verify(self.engine,data['ready'])
        stamp=self.engine.view_identity()
        self.handle=old_handle if old_handle and stamp and stamp==old_identity else ticket()
        self.plan_identity=stamp
        if not stamp or stamp!=self.view_stamp:self.view_key=ticket() if stamp else ''
        self.view_stamp=stamp
        self.selection={public_id(row):identity(row) for row in self.engine.rows}
        self.verified=bool(data['ready'])
        data.update(handle=self.handle,session=self.connection,context=self.view_key)
        return data

    def prepare(self,action):
        self.pending=None
        plan=(self.engine.update_binding_plan() if action=='updates' else self.engine.rollback_binding_plan())
        offered=[]
        for item in plan.get('updates',[]):
            slot=item.get('slot')
            require(slot in SLOTS,'Не удалось определить линию для изменения.')
            line=item.get('line') or {}
            profile=item.get('profile') or {}
            current=(str(line.get('bundle_identifier','')).removeprefix('com.apple.')+' '+str(line.get('bundle_version',''))).strip()
            proposed=(str(profile.get('identifier','')).removeprefix('com.apple.')+' '+str(profile.get('version',''))).strip()
            supplied=item.get('changes') or []
            offered.append(dict(slot=slot,current=current,proposed=proposed,resume=bool(item.get('resume_reset')),
                                changes=[export_text(v)[:320] for v in supplied][:45]))
        key=ticket()
        self.pending=(key,action,plan)
        return dict(ticket=key,action=action,choices=offered,blockers=[export_text(v) for v in plan.get('blockers',[])],
                    notes=[export_text(v) for k in ('no_update','warnings','no_rollback') for v in plan.get(k,[])])

    def operate(self,method,args,req):
        self.observation=None
        eng=self.engine
        owner=FollowUp.before(eng)
        pending=self.pending
        self.pending=None
        if method=='bind':
            ids=args.get('choices')
            require(type(ids) is dict and 0<len(ids)<=2 and all(k in SLOTS and type(v) is str and v in self.selection
                    for k,v in ids.items()),'Выбор профилей устарел. Обновите сведения об устройстве.')
            selected={s:self.selection[k] for s,k in ids.items()}
            code=eng.bind(selected)
            name='INSTALL'
        elif method in ('reset','restore'):
            picked=slots(args)
            code=eng.reset(picked) if method=='reset' else eng.restore(picked)
            name=method.upper()
        elif method=='apply':
            require(pending is not None and pending[0]==args.get('ticket'),'План устарел. Запустите проверку повторно.')
            which,plan=pending[1:]
            picked=slots(args)
            chosen=[i for i in plan['updates'] if i['slot'] in picked]
            require(len(chosen)==len(picked) and {i['slot'] for i in chosen}==set(picked),'Изменился состав плана.')
            subset=dict(plan,updates=chosen)
            name='UPDATE' if which=='updates' else 'ROLLBACK'
            req.proposed={i["slot"]:(str(i["profile"].get("identifier","")).removeprefix("com.apple."),
                                     str(i["profile"].get("version",""))) for i in chosen}
            from profile_info import review_host
            req.servers={i["slot"]:review_host(core,i["profile"],i["line"]) for i in chosen}
            text=[]
            for item in chosen:
                line,profile=item['line'],item['profile']
                current=str(line.get('bundle_identifier','')).removeprefix('com.apple.')+' '+str(line.get('bundle_version',''))
                final=str(profile.get('identifier','')).removeprefix('com.apple.')+' '+str(profile.get('version',''))
                text.append(f"SIM {SLOTS.index(item['slot'])+1} · {current} → {final}")
            if not req.ask(name,'\n'.join(text)):return dict(status='cancelled',message='Операция отменена. Устройство не изменено.')
            code=eng.update_binding_apply(subset) if which=='updates' else eng.rollback_binding_apply(subset)
        else:raise core.BuildError('Команда не поддерживается.')
        outcome=operation_outcome(name,code,eng.transcript)
        if outcome.status=='verified':
            # A completion string alone never determines the final UI status.
            if not req.confirmed or not req.targets or not owner:
                return dict(status='unconfirmed',message='Недостаточно данных для сверки. Проверьте каждую SIM на устройстве.')
            self.observation=FollowUp(owner,ticket(),method=='reset',dict(req.targets))
            return dict(status='reported',token=self.observation.token,
                        message='Получен ответ устройства. Сверяем профили по USB.')
        return dict(status=outcome.status,message=export_text(outcome.message))

    def execute(self,method,args,req):
        if method in DEVICE and not self.files_only:
            with device_session(core):
                return self._execute(method,args,req)
        return self._execute(method,args,req)

    def _execute(self,method,args,req):
        eng=self.engine
        if method=='hello':return self.intro(args.get('includeVersions') is True)
        if method=='app_release':
            from carrier_cdn.probe import check_app_release
            return check_app_release()
        if method=='probe':return self.usb()
        if method=='health':
            from carrier_cdn import ipsw
            import cryptography,lzfse,pyfsapfs,sys
            from pymobiledevice3.usbmux import list_devices
            from pymobiledevice3.lockdown import create_using_usbmux
            from pymobiledevice3.services.installation_proxy import InstallationProxyService
            from pymobiledevice3.services.os_trace import OsTraceService
            from pymobiledevice3.services.diagnostics import DiagnosticsService
            from importlib.metadata import version
            import ssl
            return dict(models=len(eng.device_models()),release=core.APP_VERSION,base=core.UPSTREAM_VERSION,
                        python=sys.version.split()[0],openssl=ssl.OPENSSL_VERSION,cryptography=cryptography.__version__,
                        transport=version('pymobiledevice3'),oldUi='tkinter' in sys.modules,filesOnly=self.files_only)
        if method=='settings':return save_options(args)
        if method=='journal':return safe_log()
        if method=='inventory':return eng.cache_inventory()
        if method=='versions':
            return bulletin(eng,dict(args,force=True),req)['versions']
        if method in ('news','changes'):
            require(self.files_only,'Для проверки выпусков нужен отдельный сеанс без USB.')
            return bulletin(eng,args,req) if method=='news' else changes(eng,args,req)
        if method in ('catalog','disk'):
            return catalog(eng,target(eng,args),req,method=='disk',preview=args.get('previewRows') is True)
        if method=='compare_original':
            from cs_packages import compare_original
            return compare_original(eng,target(eng,args),args,req)
        if method in ('archive_check','archive_import'):
            from cs_packages import check_archive
            if method=='archive_import':
                self.pending=None
            return check_archive(eng,args,req,publish=method=='archive_import')
        if method=='originals':
            from cs_packages import originals
            return originals(eng,target(eng,args),args,req)
        if method=='download':
            self.pending=None
            return download(eng,target(eng,args),args,req)
        if method=='delete':
            self.pending=None
            if args.get('all') is True:
                result=eng.clear_cache()
            else:
                selection=args.get('target')
                require(isinstance(selection,dict),'Укажите сборку для удаления.')
                identify={k:selection.get(k) for k in ('product','hardware','build')}
                before=eng.cache_inventory()
                row=next((r for r in before if all(r.get(k)==v for k,v in identify.items())),None)
                require(row is not None,'Комплект уже изменился.')
                result=eng.delete_cache_set({**identify,'version':row.get('ios','')})
            if result.status=='verified':self.forget()
            return dict(status=result.status,message=export_text(result.message))
        require(method in DEVICE and not self.files_only,'Управление устройством в этом сеансе отключено.')
        if method=='read':return self.read(req)
        require(self.handle and args.get('handle')==self.handle and self.verified,'Сначала обновите данные устройства.')
        require(self.check_connected(),'Устройство отключено или заменено. Обновите подключение.')
        if str((getattr(eng, 'snapshot', None) or {}).get('product','')).startswith('iPad'):
            require(method in ('bind','restore'), 'Для iPad доступны выбор подписанного пакета и возврат точной исходной версии.')
        if method in ('updates','rollback'):return self.prepare(method)
        preserve=False
        try:
            result=self.operate(method,args,req)
            preserve=result.get('status')=='cancelled' and not req.confirmed
            return result
        finally:
            # Always consume the write handle. Only a separate, non-authorizing view token
            # can outlive a refusal, and only for the exact same device and selectors.
            self.forget(keep_context=preserve)
