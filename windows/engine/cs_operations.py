"""Permit only checked operations with explicit, single-use selections."""
import json,os,re
import carrier_app as core
from carrier_cdn.tablets import supported_product
from gui_backend import Engine,identity,operation_outcome
from gui_polish import read_usb_ids,settings_bytes,decode_settings,write_settings,migrate_settings,SETTINGS_SCHEMA
from privacy import export_text,journal_history
from device_art import model_name
from cs_packages import require,public_id,device_view,download,catalog,target,observe_ranges
from cs_verification import FollowUp,histories,device_session,protect_selection,unreadable_profile,offer_labels
from cs_releases import bulletin,changes,cached_versions
from cs_recovery import inventory as return_files
from carrier_cdn.download_retry import firmware_download,ReadStopped,check_read

WRITE_FIELDS={
    'bind':{'handle','choices'}, 'restore':{'handle','slots'},
    'reset':{'handle','slots'}, 'apply':{'handle','ticket','slots'},
}
WRITES=frozenset(WRITE_FIELDS)
PREVIEWS=frozenset({'updates','rollback','return_files'})
DEVICE=WRITES|PREVIEWS|{'read'}
SLOTS=('kOne','kTwo')
def ticket():return os.urandom(18).hex()

def transfer_intent(method,args,files_only):
    """Check the route before opening a provider, even for an empty catalog."""
    required={'target','keys'}
    if method=='download':
        required.add('mode')
    auto=args.get('automatic',False)
    require(set(args)-{'automatic'}==required and type(auto) is bool,
            'Параметры загрузки изменились. Повторите выбор профилей.')
    if auto:
        keys=args['keys']
        require(files_only and args.get('mode','selection')=='selection' and
                type(keys) is list and 1<=len(keys)<=12 and
                all(type(k) is str and re.fullmatch('[a-f0-9]{32}',k) for k in keys) and
                len(set(keys))==len(keys),
                'Проверьте выбор профилей для автозагрузки.')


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


class SettingsConflict(SettingsUnreadable):
    """Do not resolve this by retrying the pending write on exit."""

def _settings_snapshot(p):
    # exists() returns False for permission and other I/O errors, too.
    # Only a genuinely missing file permits first-run automatic checks.
    try:
        p.stat(follow_symlinks=False)
    except FileNotFoundError:
        return {},None
    try:
        raw=settings_bytes(p)
        saved=decode_settings(raw)
        if not isinstance(saved,dict):
            raise ValueError('settings root')
        # json.loads accepts non-finite numbers and lone UTF-16 surrogates.
        # Neither can be safely round-tripped between the two runtimes.
        json.dumps(saved,ensure_ascii=False,allow_nan=False).encode('utf-8')
        if type(saved.get('settings_schema')) is int and saved['settings_schema']>SETTINGS_SCHEMA:
            raise SettingsUnreadable('Файл настроек создан более новой версией CarrierPrism. '
                                     'Данные сохранены. Для изменения настроек откройте более новую версию.')
        data,_=migrate_settings(saved)
    except SettingsUnreadable:
        raise
    except (ValueError,TypeError,RecursionError) as exc:
        raise SettingsUnreadable(
            'Не удаётся прочитать gui-settings.json. Файл оставлен без изменений. '
            'Как восстановить настройки, описано в README.txt.') from exc
    return data,raw


def preferences():
    p=core.state_root()/'gui-settings.json'
    return _settings_snapshot(p)[0],p

def _favorite(name):
    return type(name) is str and 0<len(name)<=160 and name.isprintable()


def _star_key(name):
    # Apple identifiers are ASCII. Avoid expanding a legacy display name
    # into another entry (e.g. sharp s into two characters).
    return name.upper() if name.isascii() else ''.join(
        u if len(u:=c.upper())==1 and c!='ı' else c for c in name)


def _stars(words,limit=None):
    found={}
    if isinstance(words,list):
        for s in words:
            if not _favorite(s):continue
            found.setdefault(_star_key(s),s)
            if len(found)==limit:break
    return found


def options(data):
    theme=data.get('theme')
    saved=data.get('starred_profiles') or []
    # Missing fields retain first-run defaults. A malformed stored preference
    # cannot opt in and is preserved until the user actually changes it.
    return dict(autoCheck=data.get('ios_auto',True) is True,preview=data.get('ios_rc') is True,betas=data.get('ios_betas') is True,
                autoPackages=data.get('ios_packages',True) is True,
                autoProgramCheck=data.get('program_auto',True) is True,
                notifyProgramUpdate=data.get('program_notify',True) is True,
                language='en' if data.get('language')=='en' else 'ru',
                # Only a missing preference or an explicit False allows network
                # activity. A damaged switch must not silently enable downloads.
                forceOffline=data.get('force_offline',False) is not False,
                watchProduct=data.get('ios_model','') if supported_product(data.get('ios_model')) else '',
                theme=theme if theme in ('light','dark','system') else 'system',
                compact=data.get('compact_rows') is True,conserve=data.get('memory_saver') is True,animations=data.get('motion_enabled') is not False,
                favorites=list(_stars(saved,2000).values()))

_BOOL_OPTIONS = {'compact':'compact_rows','animations':'motion_enabled','conserve':'memory_saver',
                 'forceOffline':'force_offline',
                 'autoProgramCheck':'program_auto','notifyProgramUpdate':'program_notify',
                 'autoCheck':'ios_auto','preview':'ios_rc','betas':'ios_betas','autoPackages':'ios_packages'}

def _validate_options(args):
    require(type(args) is dict, 'Не удалось прочитать параметры программы.')
    theme=args.get('theme')
    starred=args.get('favorites')
    require(theme in ('light','dark','system') and type(starred) is list and len(starred)<=2000 and
            all(_favorite(s) for s in starred),'Настройки не сохранены.')
    require(all(type(args[key]) is bool for key in _BOOL_OPTIONS if key in args),
            'Настройки не сохранены. Проверьте переключатели.')
    if 'language' in args:
        require(args['language'] in ('ru','en'),'Не удалось сохранить язык интерфейса.')
    if 'watchProduct' in args:
        product=args['watchProduct']
        require(product=='' or supported_product(product),'Не удалось сохранить выбранную модель.')

def _apply_options(old,args):
    _validate_options(args)
    retry=args.get('retryPreferenceSave',False)
    require(type(retry) is bool,'Не удалось подтвердить повторное сохранение настроек.')
    original=args.get('original')
    if original is not None:
        _validate_options(original)
    else:
        original={}
    fields=_BOOL_OPTIONS | {'watchProduct':'ios_model','theme':'theme','language':'language'}
    changes = {field:args[k] for k,field in fields.items() if k in args and args[k]!=original.get(k)}
    if original and not retry:
        # Multi-value choices can diverge in two open windows. Boolean
        # changes can only agree. Stars are merged as independent deltas.
        for key,label in (('theme','тема оформления'),('watchProduct','модель для проверки выпусков')):
            if fields[key] in changes and key in original and options(old)[key] not in (original[key],args[key]):
                raise SettingsConflict(f'В файле уже изменена {label}. Сохранённые настройки не затронуты.')
    added=_stars(args['favorites'])
    base=_stars(original.get('favorites'))
    result=dict(old,settings_schema=SETTINGS_SCHEMA,**changes)
    if original and base.keys()==added.keys():
        # A theme or auto-check change has no authority to rewrite stars.
        return result
    stored=old.get('starred_profiles',[])
    if original and type(stored) is not list:
        raise SettingsUnreadable('Неизвестный формат избранного. Сохраните копию gui-settings.json и проверьте список профилей.')
    saved=_stars(stored)
    too_many='Избранное заполнено. Уберите один из профилей и повторите.'
    if original:
        # Never construct a replacement from the first 2000 visible items.
        # A longer legacy list may shrink, but may not grow further.
        adding=added.keys()-base.keys()-saved.keys()
        removing=base.keys()-added.keys()
        for key in removing:
            saved.pop(key,None)
        for key in adding:
            saved[key]=added[key]
        require(not adding or len(saved)<=2000,too_many)
        retained,extra=[],[]
        for x in stored:
            if not _favorite(x):extra.append(x)
            elif _star_key(x) not in removing:retained.append(x)
        retained.extend(added[k] for k in adding)
        result['starred_profiles']=sorted(retained)+extra
    else:
        require(len(saved)<=2000,too_many)
        result['starred_profiles']=sorted(added.values())
    return result

def save_options(args):
    from storage_safety import data_lock
    with data_lock(core.state_root(),'settings') as state:
        if state not in ('ok','abandoned'):
            raise SettingsUnreadable('Файл настроек занят. Дождитесь сохранения в другом окне и повторите.')
        # Always reread inside the lock. After a crash only the last atomic
        # replacement is visible, and the same strict validation still applies.
        p=core.state_root()/'gui-settings.json'
        old,revision=_settings_snapshot(p)
        data=_apply_options(old,args)
        # A JSON number 1 compares equal to True in Python. A deliberate
        # repair from a number to a real switch still needs publishing.
        if data!=old or any(type(data.get(k)) is not type(old.get(k)) for k in _BOOL_OPTIONS.values()):
            _publish_options(p,data,revision)
        return options(data)

def _publish_options(p,data,revision):
    def unchanged():
        # The mutex serializes other CarrierPrism windows. A backup utility
        # or editor can still restore a different file while we write.
        try:
            current=settings_bytes(p)
        except FileNotFoundError:
            current=None
        except (OSError,ValueError) as exc:
            raise SettingsConflict('Файл настроек стал недоступен. Проверьте папку Data.') from exc
        if current!=revision:
            raise SettingsConflict('Файл настроек изменился во время сохранения.')
    try:
        from gui_polish import preserve_settings
        preserve_settings(p,revision)
        write_settings(p,data,before_replace=unchanged)
    except SettingsUnreadable:
        raise
    except (ValueError,TypeError,RecursionError) as exc:
        raise SettingsUnreadable('Файл настроек слишком большой или содержит неподдерживаемые значения. '
                                 'Предыдущие настройки сохранены. Проверьте gui-settings.json в папке Data.') from exc

def safe_log():
    return journal_history(core.log_path(for_read=True))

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
        self.eligible_slots=frozenset()
        self.pending=None
        self.plan_identity=None
        self.verified=False

    def forget(self,keep_context=False):
        if not keep_context:
            self.view_stamp=None
            self.view_key=''
        self.handle=''
        self.selection={}
        self.eligible_slots=frozenset()
        self.pending=None
        self.plan_identity=None
        self.verified=False
        self.engine.snapshot=None
        self.engine.rows=[]
        self.engine.dynamic_rows=[]
        self.engine.last_read_usb_id=None

    def check_connected(self):
        # A failed check is a real connection change. Never leave a pending
        # plan usable by a returning phone, even when its USB address matches.
        previous = self.devices
        if self.files_only or len(previous) != 1:
            self.forget()
            return False
        return self.usb()['state'] == 'one' and self.devices == previous

    def usb(self):
        require(not self.files_only,'В этом сеансе USB отключён.')
        try:ids=read_usb_ids()
        except BaseException as exc:
            self.forget()
            self.devices=()
            self.connection=''
            driver=type(exc).__name__ in ('ConnectionFailedToUsbmuxdError','ConnectionRefusedError','FileNotFoundError')
            return dict(count=0,state='service' if driver else 'busy',session='')
        if ids!=self.devices:
            self.forget()
            self.devices=ids
            self.connection=ticket()
        return dict(count=len(ids),state='one' if len(ids)==1 else 'multiple' if ids else 'empty',session=self.connection)

    def intro(self,include_versions=False,only_stored=False):
        error=''
        try:data=options(preferences()[0])
        except (OSError,ValueError,TypeError) as exc:
            data=options({'ios_auto':False,'ios_packages':False,'force_offline':True,
                          'program_auto':False,'program_notify':False})
            error=(str(exc) if isinstance(exc,SettingsUnreadable) else
                   'Настройки недоступны. Проверьте gui-settings.json в папке Data.')
            error+=' Программа запущена в автономном режиме. Автоматическая проверка и загрузка отключены.'
        models=list(self.engine.device_models())
        answer=dict(models=[dict(product=p,hardware=h,name=model_name(p)) for p,h in models],
                    settings=data,warning=error,apn=core.APN_HELP_RU)
        if include_versions:answer['versionLists']=cached_versions(dict(models),only_stored=only_stored)
        return answer

    def read(self,req):
        observation,self.observation=self.observation,None
        connection=self.usb()
        if connection['state']!='one':
            raise USBReadError(connection['state'])
        old_handle,old_identity=self.handle,self.plan_identity
        self.forget(keep_context=True)
        with firmware_download(req.stopped,req.log), observe_ranges(req.received,getattr(req,"fragment",None)):
            view=self.engine.refresh()
            if req.stopped():raise ReadStopped('Чтение отменено до загрузки каталога.')
        require(self.engine.last_read_usb_id==self.devices[0] and self.check_connected(),
                'Подключение изменилось. Повторите чтение устройства.')
        data=device_view(self.engine,view)
        histories(self.engine,data['lines'])
        if observation:data['observation']=observation.verify(self.engine,data['ready'])
        # A USB observation is useful even without the firmware catalog or a
        # recovery package. It must never confer a write ticket on its own.
        observed=FollowUp.before(self.engine)
        seen=observed[1] if observed else ()
        if not data['ready'] and self.engine.snapshot is None:
            seen=view.get('observed_slots',())
        for slot,info in data['lines'].items():
            info['identified']=slot in seen
        owner=observed if data['ready'] else None
        problem=unreadable_profile(owner)
        allowed=owner[1] if owner and not problem else {}
        self.eligible_slots=frozenset(
            slot for slot,info in data['lines'].items() if slot in allowed and info.get('usable') is True)
        if not self.eligible_slots:
            # A browsable catalog and a right to act on a card are separate.
            if data['ready']:
                for info in data['lines'].values():
                    if info.get('usable'):
                        info.update(usable=False,status=problem or 'Состав SIM не подтверждён. Проверьте линии и обновите данные.')
            self.view_stamp=None
            self.view_key=''
            data.update(handle='',session=self.connection,context='')
            return data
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
        require(action in ('updates','rollback'), 'Неизвестный вид проверки.')
        plan=(self.engine.update_binding_plan() if action=='updates' else self.engine.rollback_binding_plan())
        offered=[]
        seen=set()
        for item in plan.get('updates',[]):
            slot=item.get('slot')
            line=item.get('line') or {}
            require(slot in SLOTS and slot not in seen and line.get('slot')==slot,
                    'Данные SIM в плане не совпали. Обновите сведения об устройстве.')
            seen.add(slot)
            profile=item.get('profile') or {}
            current,proposed=offer_labels(core,action,line,profile,item.get('resume_reset'))
            supplied=item.get('changes') or []
            offered.append(dict(slot=slot,current=current,proposed=proposed,resume=bool(item.get('resume_reset')),
                                changes=[export_text(v)[:320] for v in supplied][:45]))
        key=ticket() if offered else ''
        if offered:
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
            req.planned_action=name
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
        if outcome.status=='reported':
            # This is still only an intermediate result. Require fresh evidence.
            if not req.confirmed or not req.targets or not owner:
                return dict(status='unconfirmed',message='Недостаточно данных для сверки. Проверьте каждую SIM на устройстве.')
            self.observation=FollowUp(owner,ticket(),method=='reset',dict(req.targets))
            return dict(status='reported',token=self.observation.token,message=outcome.message)
        from gui_polish import display_text
        return dict(status=outcome.status,message=export_text(display_text(outcome.message)))

    def execute(self,method,args,req):
        if method in DEVICE and not self.files_only:
            entered=False
            try:
                with device_session(core):
                    entered=True
                    return self._execute(method,args,req)
            finally:
                # A competing or interrupted session invalidates both an
                # existing plan and a proof reserved for this exact read.
                if not entered:
                    self.observation=None
                    self.forget()
        return self._execute(method,args,req)

    def _execute(self,method,args,req):
        eng=self.engine
        if method=='hello':
            if args.get('includeVersions') is not True:return self.intro()
            with firmware_download(req.stopped,req.log):
                result=self.intro(True,args.get('onlyStored') is True)
                check_read()
                return result
        if method=='app_release':
            from carrier_cdn.probe import check_app_release
            with firmware_download(req.stopped,req.log):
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
            report=dict(models=len(eng.device_models()),release=core.APP_VERSION,base=core.UPSTREAM_VERSION,
                        python=sys.version.split()[0],openssl=ssl.OPENSSL_VERSION,cryptography=cryptography.__version__,
                        transport=version('pymobiledevice3'),oldUi='tkinter' in sys.modules,filesOnly=self.files_only)
            if args.get('checkZones') is True:
                # Only an explicit packaging check, independent of the user's location.
                from datetime import datetime
                from zoneinfo import ZoneInfo
                report['zoneOffsets']=[int(datetime(2025,1,1,tzinfo=ZoneInfo(key)).utcoffset().total_seconds())
                                       for key in ('UTC','Europe/Moscow','Europe/Minsk','America/Indiana/Indianapolis')]
            return report
        if method=='settings':return save_options(args)
        if method=='journal':return safe_log()
        if method=='inventory':return eng.cache_inventory()
        if method=='versions':
            return bulletin(eng,dict(args,force=True),req)['versions']
        if method in ('news','changes'):
            require(self.files_only,'Для проверки выпусков нужен отдельный сеанс без USB.')
            return bulletin(eng,args,req) if method=='news' else changes(eng,args,req)
        if method in ('catalog','disk'):
            return catalog(eng,target(eng,args,local=method=='disk'),req,method=='disk',preview=args.get('previewRows') is True,
                           details=method=='catalog' and args.get('loadDetails') is True)
        if method=='compare_original':
            from cs_packages import compare_original
            return compare_original(eng,target(eng,args),args,req)
        if method in ('archive_check','archive_import'):
            from cs_packages import check_archive
            if method=='archive_import':
                self.pending=None
            return check_archive(eng,args,req,publish=method=='archive_import')
        if method in ('download','originals'):
            if method=='download':
                self.pending=None
            chosen=target(eng,args)
            transfer_intent(method,args,self.files_only)
            if method=='originals':
                from cs_packages import originals
                return originals(eng,chosen,args,req)
            return download(eng,chosen,args,req)
        if method=='delete_profiles':
            from cs_packages import delete_profiles
            self.pending=None
            return delete_profiles(eng,target(eng,args,local=True),args,req)
        if method=='delete':
            require(set(args)<= {'all','target'},'Для отдельных профилей используйте выборочное удаление.')
            everything=args.get('all',False)
            selection=args.get('target')
            require(type(everything) is bool and everything==(selection is None),
                    'Укажите один вариант очистки. Весь кеш или одна сборка.')
            self.pending=None
            if everything:
                req.local_intent=('CLEAR',(),None)
                result=eng.clear_cache()
            else:
                require(isinstance(selection,dict) and set(selection)<={'product','hardware','version','build'},
                        'Укажите сборку для удаления.')
                identify={k:selection.get(k) for k in ('product','hardware','build')}
                before=eng.cache_inventory()
                matches=[r for r in before if all(r.get(k)==v and isinstance(v,str) and v for k,v in identify.items())]
                require(len(matches)==1 and ('version' not in selection or selection['version']==matches[0].get('ios')),
                        'Комплект уже изменился. Обновите хранилище.')
                row=matches[0]
                record={**identify,'version':row.get('ios','')}
                require(all(isinstance(x,str) and x for x in record.values()),'Не удалось определить сборку. Обновите список.')
                req.local_intent=('DELETE_CACHE',(),frozenset(record.items()))
                result=eng.delete_cache_set(record)
            if result.status in ('verified','changed'):self.forget()
            return dict(status=result.status,message=export_text(result.message))
        require(method in DEVICE and not self.files_only,'Управление устройством в этом сеансе отключено.')
        if method=='read':return self.read(req)
        require(self.handle and args.get('handle')==self.handle and self.verified,'Сначала обновите данные устройства.')
        require(self.check_connected(),'Устройство отключено или заменено. Обновите подключение.')
        if str((getattr(eng, 'snapshot', None) or {}).get('product','')).startswith('iPad'):
            require(method in ('bind','restore','return_files'), 'Для iPad доступны выбор подписанного пакета и возврат точной исходной версии.')
        if method in PREVIEWS:
            self.pending=None
            require(set(args)=={'handle'}, 'Параметры проверки изменились. Составьте новый план.')
            # Only discovery is interruptible. The independent apply command
            # revalidates the choice and must never inherit this policy.
            with firmware_download(req.stopped,req.log), observe_ranges(req.received,req.fragment):
                check_read()
                try:
                    plan=(return_files(eng,self.eligible_slots) if method=='return_files'
                          else self.prepare(method))
                    # The last SIM read can precede a long download. Do not
                    # publish a ticket after USB removal, substitution or loss.
                    check_read()
                    require(self.check_connected(),'Подключение изменилось. Повторите чтение по USB.')
                    check_read()
                    return plan
                except ReadStopped:
                    self.pending=None
                    raise
                except BaseException:
                    self.forget()
                    raise
        preserve=False
        try:
            require(set(args)==WRITE_FIELDS[method],
                    'Команда содержит неоднозначный выбор SIM. Обновите данные и составьте план заново.')
            chosen = args.get('choices') if method=='bind' else slots(args)
            require(type(chosen) is (dict if method=='bind' else list)
                    and chosen and set(chosen) <= self.eligible_slots,
                    'Выбранная SIM недоступна для изменения. Обновите данные устройства.')
            req.selected_slots=frozenset(chosen)
            with protect_selection(eng, chosen, req):
                result=self.operate(method,args,req)
            preserve=result.get('status')=='cancelled' and not req.confirmed
            return result
        finally:
            # Always consume the write handle. Only a separate, non-authorizing view token
            # can outlive a refusal, and only for the exact same device and selectors.
            self.forget(keep_context=preserve)
