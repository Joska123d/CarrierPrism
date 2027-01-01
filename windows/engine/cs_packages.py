"""Read the exact carrier index and materialise only explicitly selected Apple bundles.
All paths originate in DynamicProvider, never from a client string. Subscription IDs never leave the worker.
"""
import contextlib,hashlib,json,re
import carrier_app as core
from carrier_cdn import integration
from carrier_cdn.provider import DynamicProvider
from carrier_cdn.errors import DynamicError, OfflineCacheMiss, SignatureError, IntegrityError, PackageReadError, storage_problem
from carrier_cdn.download_retry import firmware_download,ReadStopped,FirmwareUnavailable
from gui_backend import batch_bundle_fetcher, identity, BatchSourceProblem, eligible_for_target
from cs_status import exclusions,source_problem
from privacy import export_text
from profile_info import describe

def observe_ranges(notify,fragment=None):
    """Keep the firmware reader out of a simple local greeting and inventory."""
    from carrier_cdn.ipsw import observe_ranges as observe
    return observe(notify,fragment)

def require(condition,text):
    if not condition: raise core.BuildError(text)

def public_id(row):
    x=identity(row)
    data=json.dumps([x.identifier,x.version,x.path],separators=(',',':'),ensure_ascii=False)
    return hashlib.sha256(data.encode('utf-8')).hexdigest()[:32]

def display(row,status,info=(),notes=None,recommended=(),offered=True,international=None,evidence=None):
    from carrier_cdn.origin import confirmed
    item=str(row['identifier']).removeprefix('com.apple.')
    mode={'В комплекте':'included','Проверен':'saved','Не загружен':'cloud','Ошибка проверки':'error'}
    from carrier_cdn import catalog_facts
    preview=catalog_facts.get(row) if status=='Не загружен' else None
    if preview:
        info,international,evidence=preview
    elif status not in ('В комплекте','Проверен'):
        info,international,evidence=(),None,None
    voice=evidence.get('voiceModes') if evidence else None
    airplane=evidence.get('airplaneCalls') if evidence else None
    risk=evidence.get('beelineIncomingRisk') if evidence else None
    basis=evidence.get('fieldBasis') if evidence else None
    context=evidence.get('systemBasis') if evidence else None
    if basis and not context and status=='Проверен':
        context=catalog_facts.context(row)
    extras=('voiceModes','airplaneCalls','beelineIncomingRisk','fieldBasis','systemBasis')
    if evidence and any(k in evidence for k in extras):
        evidence={k:v for k,v in evidence.items() if k not in extras}
    return dict(key=public_id(row),name=item,version=str(row['version']),state=mode[status],
                previewFacts=bool(preview),deviceEvidence=evidence,voiceModes=voice,
                fieldBasis=basis if isinstance(basis,str) and len(basis)<=1200 else None,
                systemBasis=context,
                airplaneCalls=airplane if type(airplane) is bool else None,
                beelineIncomingRisk=risk if type(risk) is bool else None,
                eligible=offered,source='apple' if row.get('cdn') else 'app',globalFlag=international,
                original=status=='Проверен' and confirmed(row),
                notes=notes or {},recommended=list(recommended),compatibility=str(row.get('compatibility') or ''),
                features={str(k):str(v) for k,v in info})

def settings(row,target,verified):
    if not verified:return (),None,None
    board=re.sub('AP$','',target['hardware'],flags=re.I)
    try:
        raw,evidence=core.profile_snapshot(str(row['path']),board)
        if not isinstance(raw,dict):return (),None,None
        return describe(raw),raw.get('GlobalMVNO') if type(raw.get('GlobalMVNO')) is bool else None,evidence
    except (OSError,ValueError,TypeError,KeyError,AttributeError,RecursionError,core.BuildError):
        return (),None,None

def target(engine,args,*,local=False):
    raw=args.get('target')
    require(isinstance(raw,dict),'Укажите модель и версию системы.')
    result={k:raw.get(k) for k in ('product','hardware','version','build')}
    require(all(isinstance(x,str) and 0<len(x)<=48 for x in result.values()),'Данные прошивки неполные.')
    engine.validate_target(result)
    # The release picker is not the only entry point. Older data still
    # supports local review and removal without making a firmware request.
    if not local and not core.ios_capabilities(result['version'])['fetch']:
        system='iPadOS' if result['product'].startswith('iPad') else 'iOS'
        minimum='.'.join(map(str,core.IOS_READ_FLOOR))
        raise core.BuildError(f'Для загрузки профилей нужна {system} {minimum} или новее. Выберите поддерживаемую версию в «Загрузках».')
    return result

def device_view(engine,view):
    raw={identity(r):r for r in engine.rows}
    rows=[]
    for r in view['rows']:
        src=raw[r['choice']]
        package=display(src,r['cache'],r['info'],r['notes'],r['recommended'],
                        international=r.get('globalFlag'),evidence=r.get('deviceEvidence'))
        if r.get('fileNotes') and package['state'] in ('saved','included'):
            package['fileNotes']=r['fileNotes']
        rows.append(package)
    ready=bool(view['catalog_ready'] and view.get('cache_summary') and engine.dynamic_rows)
    warning=view.get('warning') or ''
    if not ready:
        reason=source_problem(warning) or export_text(warning)[:330] or 'Сведения о прошивке недоступны.'
        warning=('Каталог системы не получен. Встроенные профили доступны в разделе «Комплект». ' if rows else 'Каталог системы не получен. ')+reason
    extra=[]
    if ready:
        for src,status in view.get('download_only',()):
            info,glob,evidence=settings(src,view['device'],status=='Проверен')
            extra.append(display(src,status,info,offered=False,international=glob,evidence=evidence))
    output=dict(target=view['device'],lines=view['lines'],ready=ready,rows=rows,downloadOnly=extra,
                restriction=view.get('restriction','') if ready else '',
                warning=warning,summary=view.get('cache_summary'),excluded=[])
    if ready and integration.enabled():
        catalog_notice(output,integration.provider())
    from cs_snapshot import observe
    observe(output,engine.rows)
    return output


def catalog_notice(result,provider):
    """Use one local index and one existing review for either presentation."""
    if not isinstance(provider,DynamicProvider):
        return
    from carrier_cdn.probe import report as release_report
    t=result['target']
    known=provider.index_for(t['product'],t['build'],t['hardware'])
    if known is not None:
        provider._check_index(known,t['product'],t['build'],t['hardware'],t['version'])
    result['excluded']=exclusions(known)
    result['sigcheck']=release_report(known)
    if result['summary'].get('errors') and needs_reference(provider,known):
        result['needsReference']=True

def enumerate_rows(engine,t,req,report=True,*,preview=False):
    """For the download screen include every firmware entry, even one not eligible to bind."""
    provider=integration.provider()
    profiles,dynamic=engine.profile_inventory(t,strict=True)
    require(dynamic,'Не найдено пакетов для этой сборки. Проверьте подключение к интернету и выбор сборки.')
    offered=core.offered_profiles(profiles)
    choices={identity(r) for r in offered if eligible_for_target(core,t,r)}
    seen=set()
    rows=[]
    for row in [*dynamic,*offered]:
        key=identity(row)
        if key in seen:continue
        seen.add(key)
        rows.append(row)
    # A name-only outline allows searching a large bank while every entry is
    # being read. It contains neither an operation handle nor any claim of
    # availability, compatibility or successful signature verification.
    if preview and rows and not req.stopped():
        outline=[dict(key=public_id(row),name=str(row['identifier']).removeprefix('com.apple.'),
                      version=str(row['version']),source='apple' if row.get('cdn') else 'app',
                      eligible=False,state='checking') for row in rows]
        req.send('outline',outline=dict(target=t,rows=outline))
    stats=[]
    output=[]
    core.bundle_settings.cache_clear()
    try:
        with provider.display_snapshot(rows,stopped=req.stopped,single_pass=True,local_listing=True) as inventory:
            for n,row in enumerate(inventory):
                if req.stopped():raise ReadStopped('Проверка отменена.')
                if report:req.meter('verify',n,len(rows),'Проверка кеша')
                state=engine.cache_status(row)
                if row.get('cdn'):stats.append(state)
                info,glob,evidence=settings(row,t,state in ('В комплекте','Проверен'))
                output.append(display(row,state,info,offered=identity(row) in choices,international=glob,evidence=evidence))
    finally:core.bundle_settings.cache_clear()
    require(len(stats)==len(dynamic),'Получен противоречивый каталог. Обновите список.')
    require(len({x['key'] for x in output})==len(rows),'Профили имеют неоднозначные ключи.')
    result=dict(target=t,rows=output,summary=engine.count_cache(stats),ready=True,excluded=[])
    catalog_notice(result,provider)
    return result

def needs_reference(provider,data):
    # This flag can only *explain* a failed read. It never authenticates an
    # index or a profile, and never authorizes a write or an offline repair.
    if not data or not isinstance(provider,DynamicProvider) or provider.bundle_root is not None:
        return False
    from carrier_cdn import probe,snapshot
    return probe.report(data)['state']=='pending' and not snapshot.covers(data)


def online_check(provider,t,req,*,repair=False,details=False):
    # A cached directory from a previous run contains no session evidence.
    # A user-initiated retry should also recover immediately after a network
    # outage, without waiting for the passive refresh cooldown.
    try:
        known=provider.index_for(t['product'],t['build'],t['hardware'])
    except DynamicError:
        if not repair or provider.offline or provider.bundle_root is not None:
            raise
        req.meter('catalog',0,0,'Заново получаем повреждённый каталог',force=True)
        provider.repair_index(t['product'],t['build'],t['hardware'],t['version'])
        req.log('Каталог восстановлен по данным Apple. Прежний файл сохранён отдельно.')
        return
    refresh_facts=False
    if (details and known and known.get('source_url') and not provider.offline
            and provider.bundle_root is None):
        from carrier_cdn import probe,catalog_facts
        refresh_facts=(not catalog_facts.available(known) and
                       probe.report(known)['state'] in ('ready','ota','adapted','rotated','pending'))
    if refresh_facts or provider.needs_review(known,verify_files=True):
        provider._check_index(known,t['product'],t['build'],t['hardware'],t['version'])
        req.meter('catalog',0,0,'Сверяем каталог с оригиналами Apple',force=True)
        provider.assess_release(known,force=refresh_facts or needs_reference(provider,known))


def catalog(engine,t,req,local_only,*,preview=False,details=False):
    with core.device_operation_lock(), firmware_download(req.stopped,req.log), observe_ranges(req.received,getattr(req,"fragment",None)):
        provider=integration.provider()
        # A queued refresh may start after connectivity changed. Treat it
        # exactly like a disk request, including the empty-catalog response.
        local_only=local_only or (isinstance(provider,DynamicProvider) and provider.offline)
        scope=contextlib.nullcontext()
        if local_only:
            index=provider.index_for(t['product'],t['build'],t['hardware'])
            if index is None:
                return dict(target=t,ready=False,rows=[],summary=None,warning='На компьютере ещё нет каталога этой сборки.')
            if isinstance(provider,DynamicProvider):
                scope=provider.local_catalog(index)
        req.meter('catalog',0,0,'Читаем каталог с диска' if local_only else 'Читаем каталог Apple',force=True)
        if not local_only and isinstance(provider,DynamicProvider):
            online_check(provider,t,req,repair=True,details=details)
            if not provider.offline and provider.bundle_root is None:
                scope=provider.catalog_retry.request((t['product'],t['hardware'],t['build'],t['version']))
        with scope:
            return enumerate_rows(engine,t,req,preview=preview)

@contextlib.contextmanager
def observe_fetches(provider):
    """Count entries actually requested from the network. The original source,
    model checks and signature checks stay in the normal materialize path.
    This replaces an otherwise redundant pre-flight validation of every file."""
    original=provider.fetcher
    fetched=[0]
    def collect(**params):
        from carrier_cdn.ipsw import fetch_bundle
        result=(original or fetch_bundle)(**params)
        fetched[0]+=1
        return result
    provider.fetcher=collect
    try:yield fetched
    finally:provider.fetcher=original

class ReadbackError(core.BuildError):
    """The completed transfer is unusable on the actual disk."""


READBACK_TEXT='Файлы пакета не прошли повторную проверку на диске. Скачайте пакет ещё раз.'


def single_status(engine,t,row):
    # The display receipt is bound to this exact verified cache row.
    # Batches always use an independent disk check before returning totals.
    if engine.cache_status(row)!='Проверен':
        raise ReadbackError(READBACK_TEXT)
    info,glob,evidence=settings(row,t,True)
    return display(row,'Проверен',info,offered=eligible_for_target(core,t,row),international=glob,evidence=evidence)


def missing_status(target,row):
    return display(row,'Не загружен',offered=eligible_for_target(core,target,row))

def compare_original(engine,t,args,req):
    from carrier_cdn.origin import compare
    with core.device_operation_lock(), firmware_download(req.stopped,req.log), observe_ranges(req.received,getattr(req,"fragment",None)):
        p=integration.provider()
        require(not p.offline,'В автономном режиме сверка с Apple недоступна.')
        candidates=[r for r in p.profiles(t) if public_id(r)==args.get('key')]
        require(len(candidates)==1,'Пакет отсутствует в этой сборке.')
        req.meter('catalog',0,0,'Сверяем оригинал с Apple',force=True)
        selected=candidates[0]
        result=compare(p,t,selected)
        # compare() reads the Apple image and the bundle payload. A broken
        # sibling metadata.json must not make an otherwise matching payload
        # eligible for a plan. Re-read this exact entry without a download.
        item=None
        if result['same'] and result['signed']:
            core.bundle_settings.cache_clear()
            try:
                with p.display_snapshot():
                    item=single_status(engine,t,selected)
            except ReadbackError:
                pass
            finally:
                core.bundle_settings.cache_clear()
        return dict(result,target=t,key=public_id(selected),item=item)


def _confirm_automatic(provider,args,chosen):
    if args.get('automatic') is not True:
        return
    from storage_safety import automatic_allowed,manual_only
    exclusions=manual_only(provider.cache.root)
    require(len(chosen)<=12 and all(automatic_allowed(exclusions,r['cdn']) for r in chosen),
            'Выбор для автозагрузки изменился. Удалённые пакеты можно скачать вручную.')


def originals(engine,t,args,req):
    from carrier_cdn.originals import save
    with core.device_operation_lock(), firmware_download(req.stopped,req.log), observe_ranges(req.received,getattr(req,"fragment",None)):
        p=integration.provider()
        require(not p.offline and p.bundle_root is None,'Для сверки необходим доступ к Apple.')
        keys=args.get('keys')
        require(type(keys) is list and 0<len(keys)<=2500 and
                all(isinstance(k,str) and re.fullmatch('[a-f0-9]{32}',k) for k in keys) and
                len(keys)==len(set(keys)), 'Выберите профили для сохранения.')
        dynamic=p.profiles(t)
        index={public_id(row):row['cdn']['bundle'] for row in dynamic}
        require(len(index)==len(dynamic) and all(k in index for k in keys),'Пакеты отсутствуют в этой сборке.')
        if args.get('automatic') is True:
            _confirm_automatic(p,args,[r for r in dynamic if public_id(r) in keys])
        data=p.index_for(t['product'],t['build'],t['hardware'])
        require(data,'Откройте каталог этой сборки.')
        p._check_index(data,t['product'],t['build'],t['hardware'],t['version'])
        saved=save(data,[index[k] for k in keys],
                   lambda n,total,label:req.meter('originals',n,total,label,force=n==0),
                   automatic=args.get('automatic') is True)
        # Bind the successful response to this request, not just its cardinality.
        # ZIP metadata remains untrusted and is independently checked on import.
        return dict(saved,target=t,keys=list(keys))


def check_archive(engine,args,req,*,publish=False):
    from carrier_cdn.originals import recheck
    with core.device_operation_lock(), firmware_download(req.stopped,req.log), observe_ranges(req.received,getattr(req,"fragment",None)):
        p=integration.provider()
        require(not p.offline and p.bundle_root is None,'Для сверки необходим доступ к Apple.')
        method='archive_import' if publish else 'archive_check'
        result=recheck(args.get('filename'),dict(engine.device_models()),
                       lambda n,total,label:req.meter(method,n,total,label,force=n==0),
                       provider=p if publish else None, stamp=args.get('stamp') if publish else None)
        if not publish:
            return result
        data=enumerate_rows(engine,result['target'],req)
        valid={row['name']+' '+row['version'] for row in data['rows']
               if row['source']=='apple' and row['state']=='saved' and row.get('original')}
        require(valid.issuperset(result['approved']),'Повторная проверка кеша не пройдена.')
        return data


def delete_profiles(engine,t,args,req):
    """Resolve opaque row IDs offline. Never take a path or a delete-all flag."""
    from carrier_cdn.errors import DynamicError
    from carrier_cdn.paths import cdn_cache_root,cdn_data_root
    from carrier_cdn.os_labels import os_title
    from storage_safety import (local_tree,profile_selection,remove_profiles,selection_summary,
                                standard_cache_location,ManualStateError,RemovalInterrupted)
    from gui_polish import cache_set_path
    from device_art import model_name
    keys=args.get('keys')
    require(set(args)=={'target','keys'} and type(keys) is list and 0<len(keys)<=5000
            and all(type(k) is str and re.fullmatch('[a-f0-9]{32}',k) for k in keys)
            and len(set(keys))==len(keys),'Выберите скачанные профили одной сборки.')
    require(standard_cache_location(),'Нестандартные пути кеша. Удаление недоступно.')
    with core.device_operation_lock():
        root=cdn_cache_root()
        indexes=cdn_data_root()/'indexes'
        require(local_tree(root) and local_tree(indexes) and indexes.is_dir() and root.is_dir(),
                'Хранилище изменилось. Проверьте кеш выбранной сборки.')
        root=root.resolve(strict=True)
        board=cache_set_path(root,t['product'],t['hardware'],t['build'],engine.device_models())
        # A local provider has no network fallback or access to the active USB selection.
        provider=DynamicProvider(offline=True,cache_root=root,index_root=indexes)
        require(provider.bundle_root is None,'Удаление доступно только для скачанных пакетов.')

        def lookup():
            rows=provider.profiles(t)
            index={public_id(row):row for row in rows}
            require(len(rows)==len(index) and all(k in index for k in keys),
                    'Состав каталога изменился. Обновите список профилей.')
            return [index[k] for k in keys]

        def verified(rows):
            entries=[]
            for n,row in enumerate(rows):
                req.meter('verify',n,len(rows),'Проверяем выбранные файлы')
                cdn=row['cdn']
                folder=provider.cache.get(t['product'],t['build'],row['version'],cdn['bundle'],
                                          row['identifier'],hardware=t['hardware'])
                entries.append(folder.parent)
            return profile_selection(root,board,entries)

        rows=lookup()
        def result(status,message,items=()):
            return dict(target=t,status=status,message=message,items=list(items))

        def reread(message):
            # A locked file can interrupt a batch. Never turn its remaining rows into successes.
            updates=[]
            for row in rows:
                try:
                    found=provider.cached_bundle(row['path'],strict=True)
                except (OSError,ValueError,core.BuildError):
                    updates.append(display(row,'Ошибка проверки',offered=False))
                else:
                    if found is None:updates.append(missing_status(t,row))
            return result('changed',message,updates)

        try:
            approved=verified(rows)
        except (OSError,DynamicError):
            return reread('Файлы недоступны или изменились. Удаление отменено. Проверьте кеш.')
        title=f"{model_name(t['product'])} · {os_title(t['product'],t['build'],t['version'])}"
        details=selection_summary(approved,profiles=True)
        from storage_safety import DOWNLOAD_NOTICE
        notice=title+'\n'+details+'\n'+DOWNLOAD_NOTICE
        req.local_intent=('DELETE_PROFILES',tuple(keys),frozenset(t.items()))
        if not req.ask('DELETE_PROFILES',notice,profile_keys=keys,cache_target=t):
            return result('cancelled','Удаление отменено. Файлы сохранены.')
        try:
            if (not standard_cache_location() or not local_tree(indexes) or not local_tree(cdn_cache_root()) or
                    cdn_cache_root().resolve(strict=True)!=root or verified(lookup())!=approved):
                return reread('Состав выбранных профилей изменился. Удаление отменено.')
            req.meter('verify',len(rows),len(rows),'Удаляем выбранные копии',force=True)
            remove_profiles(root,board,approved)
        except (ManualStateError,RemovalInterrupted) as exc:
            return reread(str(exc))
        except (OSError,DynamicError,core.BuildError):
            return reread('Удаление остановлено. Проверьте кеш и закройте программы, занявшие файлы.')
        finally:
            core.bundle_settings.cache_clear()
        message=(f"{rows[0]['identifier'].removeprefix('com.apple.')} {rows[0]['version']} · копия удалена с ПК"
                 if len(rows)==1 else f'Удалено с ПК · {details}')
        return result('verified',message,(missing_status(t,row) for row in rows))


def download(engine,t,args,req):
    mode=args.get('mode')
    keys=args.get('keys')
    require(type(keys) is list and len(keys)<=5000 and all(isinstance(k,str) and re.fullmatch('[a-f0-9]{32}',k) for k in keys),
            'Проверьте выбор пакетов.')
    require(len(set(keys))==len(keys),'В запросе есть повторяющиеся пакеты.')
    require(mode=='all' and not keys or mode=='selection' and len(keys)>0,'Для скачивания выберите хотя бы один пакет.')
    report=[];issues=[];stopped=False;interruption=''
    verified=signature_streak=0
    from_network=set()
    unsupported=False
    with core.device_operation_lock(), firmware_download(req.stopped,req.log) as policy, observe_ranges(req.received,getattr(req,"fragment",None)):
        req.meter('catalog',0,0,'Проверяем сборку системы',force=True)
        provider=integration.provider()
        local=isinstance(provider,DynamicProvider) and provider.offline
        if local:
            require(args.get('automatic') is not True,'В автономном режиме автозагрузка отключена.')
        elif isinstance(provider,DynamicProvider):
            online_check(provider,t,req)
        dynamic=provider.profiles(t)
        index={public_id(r):r for r in dynamic}
        require(dynamic and len(index)==len(dynamic),'Для выбранной сборки нет однозначного каталога.')
        require(all(k in index for k in keys),'Пакет отсутствует в выбранной прошивке. Обновите список.')
        chosen=[index[k] for k in keys] if mode=='selection' else dynamic
        _confirm_automatic(provider,args,chosen)
        total=len(chosen)
        req.log(('Проверка кеша · ' if local else 'Загрузка на компьютер · ')+str(total)+(' · '+chosen[0]['label'] if total==1 else ''))
        policy.index=False
        policy.interrupt_network=True
        core.bundle_settings.cache_clear()
        try:
            use_display = total > 1 and type(provider) is DynamicProvider
            stream = use_display and total >= 64 and provider.bundle_root is None
            first_pass = (provider.display_snapshot(chosen,stopped=req.stopped,single_pass=True)
                          if stream else contextlib.nullcontext(chosen))
            with batch_bundle_fetcher(provider,t),observe_fetches(provider) as fetches,first_pass as ordered:
                for i,row in enumerate(ordered):
                    if req.stopped():stopped=True;break
                    title=str(row['label'])
                    key=public_id(row)
                    req.meter('download',i,total,title,force=i==0,verified=verified,key=key,failures=len(issues))
                    try:
                        previous=fetches[0]
                        # Only an already verified local hit in a batch can
                        # provide its own display fields. Single items and new
                        # downloads are independently reopened before display.
                        if not use_display:
                            provider.materialize(row)
                            if total==1:req.meter('disk',0,1,'Сверяем файлы на диске',force=True,key=key)
                        with (contextlib.nullcontext() if stream else provider.display_snapshot()):
                            if use_display:
                                provider.transfer_for_display(row)
                            data=single_status(engine,t,row)
                        if fetches[0]!=previous:from_network.add(key)
                        report.append(data)
                        verified+=1
                        req.item(data)
                        signature_streak=0
                    except ReadStopped:
                        stopped=True;break
                    except ReadbackError:
                        signature_streak=0
                        req.log(title+' · '+READBACK_TEXT)
                        issues.append(dict(key=key,title=title,reason=READBACK_TEXT,kind='readback'))
                    except OfflineCacheMiss:
                        # A stale queue can have hundreds of missing rows.
                        # Report the common cause once, retaining verified hits.
                        interruption='Пакета нет на компьютере. Для загрузки нужен доступ к интернету.'
                        issues.append(dict(key=key,title=title,reason=interruption,kind='source'))
                        req.log(interruption)
                        break
                    except (FirmwareUnavailable,BatchSourceProblem) as exc:
                        interruption=source_problem(exc) or (export_text(exc) if isinstance(exc,FirmwareUnavailable)
                            else 'Не удалось прочитать архив для выбранной сборки. Обновите список выпусков и повторите.')
                        kind=exc.public_code if isinstance(exc,FirmwareUnavailable) else 'source'
                        issues.append(dict(key=key,title=title,reason=interruption,kind=kind))
                        req.log(interruption)
                        break
                    except Exception as exc:
                        problem=storage_problem(exc)
                        if problem is not None:
                            interruption=str(problem)
                            issues.append(dict(key=key,title=title,reason=interruption,kind=problem.kind))
                            req.log(title+' · '+interruption)
                            break
                        signature_streak = signature_streak+1 if isinstance(exc, SignatureError) else 0
                        kind=('signature' if signature_streak else 'integrity' if isinstance(exc,IntegrityError)
                              else 'extract' if isinstance(exc,PackageReadError) else 'package')
                        if kind=='extract' and (detail:=source_problem(exc.__cause__)):
                            why=detail
                            kind='source'
                        else:
                            why=export_text(core.explain_error(exc))[:500]
                        if signature_streak:
                            from carrier_cdn.os_labels import os_title
                            if isinstance(provider,DynamicProvider):
                                known=provider.index_for(t['product'],t['build'],t['hardware'])
                                if needs_reference(provider,known):
                                    kind='reference'
                                    why=('Подпись пакета не подтверждена. Нет контрольных данных для этой сборки. '
                                         'Проверьте подключение к интернету, откройте каталог заново и повторите загрузку. '
                                         'До успешной проверки установка недоступна.')
                            why=f"{os_title(t['product'],t['build'],t['version'])} · {why}"
                        if signature_streak>=3 and i+1<total:
                            unsupported=True
                            why=f'Три ошибки подписи подряд. Осталось без проверки {total-i-1}. '+why
                        req.log(title+' · '+why)
                        issues.append(dict(key=key,title=title,reason=why,kind=kind))
                        if unsupported:break
                    req.meter('download',i+1,total,title,key=key,verified=verified,failures=len(issues))
                if len(report)+len(issues)<total and not interruption and not unsupported:stopped=True
            if total>1 and report:
                req.meter('disk',0,len(report),'Сверяем файлы на диске',force=True)
                retained=[]
                # Complete a fresh, independent read even if the transfer
                # was cancelled. No data from the progress UI crosses here.
                verify=[index[item['key']] for item in report]
                reads=(provider.display_snapshot(verify,include_settings=False,single_pass=True)
                       if type(provider) is DynamicProvider and len(verify)>=64
                       else contextlib.nullcontext(verify))
                with reads as ordered:
                    for i,(data,row) in enumerate(zip(report,ordered,strict=True)):
                        if engine.cache_status(row)=='Проверен':
                            retained.append(data)
                        else:
                            issues.append(dict(key=data['key'],title=str(row['label']),reason=READBACK_TEXT,kind='readback'))
                        req.meter('disk',i+1,len(report),'Сверяем файлы на диске')
                req.meter('disk',len(report),len(report),'Файлы проверены',force=True)
                report=retained
        finally:core.bundle_settings.cache_clear()
    # A row that failed the independent readback is no longer a saved
    # package. Keep transfer bytes for diagnostics, count only usable rows.
    fetched=sum(item['key'] in from_network for item in report)
    hits=len(report)-fetched
    state='interrupted' if interruption else 'cancelled' if stopped else 'failed' if issues else 'verified'
    if state=='verified':require(len(report)==total,'Сверка пакетов не завершена.')
    message={'verified':'Загрузка завершена','cancelled':'Загрузка отменена','failed':'Не все пакеты загружены','interrupted':'Загрузка прервана'}[state]
    if local and state=='verified':message='Сохранённые пакеты проверены'
    if state=='failed' and total==1:message='Пакет не загружен'
    if unsupported:message='Загрузка остановлена после трёх ошибок подписи Apple'
    req.log(f'{message} · проверено {len(report)} из {total} · получено {fetched} · уже в кеше {hits} · ошибок {len(issues)}')
    return dict(status=state,message=message,target=t,total=total,saved=len(report),existing=hits,fetched=fetched,
                items=report,issues=issues,bytes=req.amount,interruption=interruption)
