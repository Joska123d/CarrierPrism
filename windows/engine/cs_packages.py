"""Read the exact carrier index and materialise only explicitly selected Apple bundles.
All paths originate in DynamicProvider, never from a client string. Subscription IDs never leave the worker.
"""
import contextlib,hashlib,json,re
import carrier_app as core
from carrier_cdn import integration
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
    item=str(row['identifier']).removeprefix('com.apple.')
    mode={'В комплекте':'included','Проверен':'saved','Не загружен':'cloud','Ошибка проверки':'error'}
    return dict(key=public_id(row),name=item,version=str(row['version']),state=mode[status],
                eligible=offered,source='apple' if row.get('cdn') else 'app',globalFlag=international,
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
    return dict(target=t,rows=output,summary=engine.count_cache(stats),ready=True,excluded=exclusions(t))

def catalog(engine,t,req,local_only,*,preview=False):
    with core.device_operation_lock(), firmware_download(req.stopped,req.log), observe_ranges(req.received):
        provider=integration.provider()
        if local_only and provider.index_for(t['product'],t['build'],t['hardware']) is None:
            return dict(target=t,ready=False,rows=[],summary=None,warning='На компьютере ещё нет каталога этой сборки.')
        req.meter('catalog',0,0,'Читаем каталог Apple',force=True)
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

def single_status(engine,t,row):
    # Read again from disk with no display memoization. This verifies the actual installed
    # bytes, model, build, board and Apple signature separately from the transfer.
    if engine.cache_status(row)!='Проверен':
        raise core.BuildError('Проверка сохранённого пакета не пройдена.')
    info,glob=settings(row,t,True)
    return display(row,'Проверен',info,offered=core.is_suitable(row),international=glob)

def download(engine,t,args,req):
    mode=args.get('mode')
    keys=args.get('keys')
    require(type(keys) is list and len(keys)<=5000 and all(isinstance(k,str) and re.fullmatch('[a-f0-9]{32}',k) for k in keys),
            'Проверьте выбор пакетов.')
    require(len(set(keys))==len(keys),'В запросе есть повторяющиеся пакеты.')
    require(mode=='all' and not keys or mode=='selection' and len(keys)>0,'Для скачивания выберите хотя бы один пакет.')
    report=[];issues=[];stopped=False;network=''
    verified=hits=fetched=0
    with core.device_operation_lock(), firmware_download(req.stopped,req.log) as policy, observe_ranges(req.received):
        req.meter('catalog',0,0,'Проверяем сборку системы',force=True)
        provider=integration.provider()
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
                        provider.materialize(row)
                        if total==1:req.meter('disk',0,1,'Сверяем файлы на диске',force=True,key=key)
                        # One independent readback per bundle. Only its settings may reuse
                        # that read. Final verification does not share the snapshot.
                        with provider.display_snapshot():
                            data=single_status(engine,t,row)
                        if fetches[0]==previous:hits+=1
                        else:fetched+=1
                        report.append(data)
                        verified+=1
                        req.item(data)
                    except ReadStopped:
                        stopped=True;break
                    except (FirmwareUnavailable,BatchSourceProblem) as exc:
                        network=source_problem(exc) or (export_text(exc) if isinstance(exc,FirmwareUnavailable)
                            else 'Не удалось прочитать архив для выбранной сборки. Обновите список выпусков и повторите.')
                        issues.append(dict(key=key,title=title,reason=network))
                        req.log(network)
                        break
                    except Exception as exc:
                        why=export_text(core.explain_error(exc))[:500]
                        req.log(title+' · '+why)
                        issues.append(dict(key=key,title=title,reason=why))
                    req.meter('download',i+1,total,title,key=key,verified=verified,failures=len(issues))
                if len(report)+len(issues)<total and not network:stopped=True
            if total>1 and report:
                req.meter('disk',0,len(report),'Сверяем файлы на диске',force=True)
                retained=[]
                for i,data in enumerate(report):
                    row=index[data['key']]
                    if engine.cache_status(row)=='Проверен':
                        retained.append(data)
                    else:
                        issues.append(dict(key=data['key'],title=str(row['label']),reason='Файлы изменились после проверки.'))
                    req.meter('disk',i+1,len(report),'Сверяем файлы на диске')
                req.meter('disk',len(report),len(report),'Файлы проверены',force=True)
                report=retained
        finally:core.bundle_settings.cache_clear()
    state='interrupted' if network else 'cancelled' if stopped else 'failed' if issues else 'verified'
    if state=='verified':require(len(report)==total,'Сверка пакетов не завершена.')
    message={'verified':'Загрузка завершена','cancelled':'Загрузка отменена','failed':'Есть ошибки проверки','interrupted':'Загрузка прервана'}[state]
    req.log(f'{message} · проверено {len(report)} из {total} · получено {fetched} · уже в кеше {hits} · ошибок {len(issues)}')
    return dict(status=state,message=message,target=t,total=total,saved=len(report),existing=hits,fetched=fetched,
                items=report,issues=issues,bytes=req.amount,interruption=network)
