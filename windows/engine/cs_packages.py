"""Read the exact carrier index and materialise only explicitly selected Apple bundles.
All paths originate in DynamicProvider, never from a client string. Subscription IDs never leave the worker.
"""
import contextlib,hashlib,json,re
import carrier_app as core
from carrier_cdn import integration
from carrier_cdn.provider import DynamicProvider
from carrier_cdn.errors import SignatureError, IntegrityError, PackageReadError, storage_problem
from carrier_cdn.ipsw import observe_ranges,fetch_bundle
from carrier_cdn.download_retry import firmware_download,ReadStopped,FirmwareUnavailable
from gui_backend import batch_bundle_fetcher, identity, BatchSourceProblem
from cs_status import exclusions,source_problem
from privacy import export_text
from profile_info import describe

def require(condition,text):
    if not condition: raise core.BuildError(text)

def public_id(row):
    x=identity(row)
    data=json.dumps([x.identifier,x.version,x.path],separators=(',',':'),ensure_ascii=False)
    return hashlib.sha256(data.encode('utf-8')).hexdigest()[:32]

def display(row,status,info=(),notes=None,recommended=(),offered=True,international=None):
    from carrier_cdn.origin import confirmed
    item=str(row['identifier']).removeprefix('com.apple.')
    mode={'В комплекте':'included','Проверен':'saved','Не загружен':'cloud','Ошибка проверки':'error'}
    from carrier_cdn import catalog_facts
    preview=catalog_facts.get(row) if status=='Не загружен' else None
    if preview:
        info,international=preview
    return dict(key=public_id(row),name=item,version=str(row['version']),state=mode[status],
                previewFacts=bool(preview),
                eligible=offered,source='apple' if row.get('cdn') else 'app',globalFlag=international,
                original=status=='Проверен' and confirmed(row),
                notes=notes or {},recommended=list(recommended),compatibility=str(row.get('compatibility') or ''),
                features={str(k):str(v) for k,v in info})

def settings(row,target,verified):
    if not verified:return (),None
    board=re.sub('AP$','',target['hardware'],flags=re.I)
    try:
        raw=core.bundle_settings(str(row['path']),board)
        if not isinstance(raw,dict):return (),None
        return describe(raw),raw.get('GlobalMVNO') if type(raw.get('GlobalMVNO')) is bool else None
    except (OSError,ValueError,TypeError,KeyError,AttributeError,RecursionError,core.BuildError):
        return (),None

def target(engine,args):
    raw=args.get('target')
    require(isinstance(raw,dict),'Укажите модель и версию системы.')
    result={k:raw.get(k) for k in ('product','hardware','version','build')}
    require(all(isinstance(x,str) and 0<len(x)<=48 for x in result.values()),'Данные прошивки неполные.')
    engine.validate_target(result)
    return result

def device_view(engine,view):
    raw={identity(r):r for r in engine.rows}
    rows=[]
    for r in view['rows']:
        src=raw[r['choice']]
        rows.append(display(src,r['cache'],r['info'],r['notes'],r['recommended']))
    ready=bool(view['catalog_ready'] and view.get('cache_summary') and engine.dynamic_rows)
    warning=view.get('warning') or ''
    if not ready:
        reason=source_problem(warning) or export_text(warning)[:330] or 'Сведения о прошивке недоступны.'
        warning=('Каталог системы не получен. Показаны только встроенные пакеты. ' if rows else 'Каталог системы не получен. ')+reason
    return dict(target=view['device'],lines=view['lines'],ready=ready,rows=rows,
                warning=warning,summary=view.get('cache_summary'),excluded=exclusions(view['device']) if ready else [])

def enumerate_rows(engine,t,req,report=True,*,preview=False):
    """For the download screen include every firmware entry, even one not eligible to bind."""
    provider=integration.provider()
    dynamic=provider.profiles(t)
    require(dynamic,'Не найдено пакетов для этой сборки. Проверьте подключение к интернету и выбор сборки.')
    offered=core.offered_profiles(engine._profiles(t))
    choices={identity(r) for r in offered if not t['product'].startswith('iPad') or (r.get('cdn') and int(r.get('compatibility_score',0))>=300)}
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
        with provider.display_snapshot(rows,stopped=req.stopped) as inventory:
            for n,row in enumerate(inventory):
                if req.stopped():raise ReadStopped('Проверка отменена.')
                if report:req.meter('verify',n,len(rows),'Проверка кеша')
                state=engine.cache_status(row)
                if row.get('cdn'):stats.append(state)
                info,glob=settings(row,t,state in ('В комплекте','Проверен'))
                output.append(display(row,state,info,offered=identity(row) in choices,international=glob))
    finally:core.bundle_settings.cache_clear()
    require(len(stats)==len(dynamic),'Получен противоречивый каталог. Обновите список.')
    require(len({x['key'] for x in output})==len(rows),'Профили имеют неоднозначные ключи.')
    from carrier_cdn.probe import report as release_report
    result=dict(target=t,rows=output,summary=engine.count_cache(stats),ready=True,excluded=exclusions(t))
    if isinstance(provider,DynamicProvider):
        known=provider.index_for(t['product'],t['build'],t['hardware'])
        result['sigcheck']=release_report(known)
        if 'Ошибка проверки' in stats and needs_reference(provider,known):
            result['needsReference']=True
    return result

def needs_reference(provider,data):
    # This flag can only *explain* a failed read. It never authenticates an
    # index or a profile, and never authorizes a write or an offline repair.
    if not data or not isinstance(provider,DynamicProvider) or provider.bundle_root is not None:
        return False
    from carrier_cdn import probe,snapshot
    return (probe.report(data)['state']=='pending' and
            snapshot.catalog(data['device'],data['build'],data['hardware']) is None)


def online_check(provider,t,req):
    # A cached directory from a previous run contains no session evidence.
    # A user-initiated retry should also recover immediately after a network
    # outage, without waiting for the passive refresh cooldown.
    known=provider.index_for(t['product'],t['build'],t['hardware'])
    if provider.needs_review(known,verify_files=True):
        provider._check_index(known,t['product'],t['build'],t['hardware'],t['version'])
        req.meter('catalog',0,0,'Сверяем каталог с оригиналами Apple',force=True)
        provider.assess_release(known,force=needs_reference(provider,known))


def catalog(engine,t,req,local_only,*,preview=False):
    with core.device_operation_lock(), firmware_download(req.stopped,req.log), observe_ranges(req.received):
        provider=integration.provider()
        if local_only and provider.index_for(t['product'],t['build'],t['hardware']) is None:
            return dict(target=t,ready=False,rows=[],summary=None,warning='На компьютере ещё нет каталога этой сборки.')
        req.meter('catalog',0,0,'Читаем каталог Apple',force=True)
        if not local_only and isinstance(provider,DynamicProvider):
            online_check(provider,t,req)
        return enumerate_rows(engine,t,req,preview=preview)

@contextlib.contextmanager
def observe_fetches(provider):
    """Count entries actually requested from the network. The original source,
    model checks and signature checks stay in the normal materialize path.
    This replaces an otherwise redundant pre-flight validation of every file."""
    original=provider.fetcher
    fetched=[0]
    def collect(**params):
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
    info,glob=settings(row,t,True)
    return display(row,'Проверен',info,offered=core.is_suitable(row),international=glob)

def compare_original(engine,t,args,req):
    from carrier_cdn.origin import compare
    with core.device_operation_lock(), firmware_download(req.stopped,req.log), observe_ranges(req.received):
        p=integration.provider()
        candidates=[r for r in p.profiles(t) if public_id(r)==args.get('key')]
        require(len(candidates)==1,'Пакет отсутствует в этой сборке.')
        req.meter('catalog',0,0,'Сверяем оригинал с Apple',force=True)
        return compare(p,t,candidates[0])


def originals(engine,t,args,req):
    from carrier_cdn.originals import save
    with core.device_operation_lock(), firmware_download(req.stopped,req.log), observe_ranges(req.received):
        p=integration.provider()
        require(not p.offline and p.bundle_root is None,'Для сверки необходим доступ к Apple.')
        keys=args.get('keys')
        require(type(keys) is list and 0<len(keys)<=2500 and
                all(isinstance(k,str) and re.fullmatch('[a-f0-9]{32}',k) for k in keys) and
                len(keys)==len(set(keys)), 'Выберите профили для сохранения.')
        dynamic=p.profiles(t)
        index={public_id(row):row['cdn']['bundle'] for row in dynamic}
        require(len(index)==len(dynamic) and all(k in index for k in keys),'Пакеты отсутствуют в этой сборке.')
        data=p.index_for(t['product'],t['build'],t['hardware'])
        require(data,'Откройте каталог этой сборки.')
        p._check_index(data,t['product'],t['build'],t['hardware'],t['version'])
        return save(data,[index[k] for k in keys],
                    lambda n,total,label:req.meter('originals',n,total,label,force=n==0),
                    automatic=args.get('automatic') is True)


def check_archive(engine,args,req,*,publish=False):
    from carrier_cdn.originals import recheck
    with core.device_operation_lock(), firmware_download(req.stopped,req.log), observe_ranges(req.received):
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
    with core.device_operation_lock(), firmware_download(req.stopped,req.log) as policy, observe_ranges(req.received):
        req.meter('catalog',0,0,'Проверяем сборку системы',force=True)
        provider=integration.provider()
        if isinstance(provider,DynamicProvider):
            online_check(provider,t,req)
        dynamic=provider.profiles(t)
        index={public_id(r):r for r in dynamic}
        require(dynamic and len(index)==len(dynamic),'Для выбранной сборки нет однозначного каталога.')
        require(all(k in index for k in keys),'Пакет отсутствует в выбранной прошивке. Обновите список.')
        chosen=[index[k] for k in keys] if mode=='selection' else dynamic
        total=len(chosen)
        req.log('Загрузка на компьютер · '+str(total)+(' · '+chosen[0]['label'] if total==1 else ''))
        policy.index=False
        core.bundle_settings.cache_clear()
        try:
            with batch_bundle_fetcher(provider,t),observe_fetches(provider) as fetches:
                for i,row in enumerate(chosen):
                    if req.stopped():stopped=True;break
                    title=str(row['label'])
                    key=public_id(row)
                    req.meter('download',i,total,title,force=i==0,verified=verified,key=key,failures=len(issues))
                    try:
                        previous=fetches[0]
                        # Only an already verified local hit in a batch can
                        # provide its own display fields. Single items and new
                        # downloads are independently reopened before display.
                        use_display = total > 1 and type(provider) is DynamicProvider
                        if not use_display:
                            provider.materialize(row)
                            if total==1:req.meter('disk',0,1,'Сверяем файлы на диске',force=True,key=key)
                        with provider.display_snapshot():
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
                    except (FirmwareUnavailable,BatchSourceProblem) as exc:
                        interruption=source_problem(exc) or (export_text(exc) if isinstance(exc,FirmwareUnavailable)
                            else 'Не удалось прочитать архив для выбранной сборки. Обновите список выпусков и повторите.')
                        issues.append(dict(key=key,title=title,reason=interruption,kind='source'))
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
                reads=(provider.display_snapshot(verify,include_settings=False)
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
    if state=='failed' and total==1:message='Пакет не загружен'
    if unsupported:message='Загрузка остановлена после трёх ошибок подписи Apple'
    req.log(f'{message} · проверено {len(report)} из {total} · получено {fetched} · уже в кеше {hits} · ошибок {len(issues)}')
    return dict(status=state,message=message,target=t,total=total,saved=len(report),existing=hits,fetched=fetched,
                items=report,issues=issues,bytes=req.amount,interruption=interruption)
