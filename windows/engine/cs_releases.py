"""Discover current versions at runtime. No device handle, installs or package downloads."""
import os
import re
from pathlib import Path
from datetime import datetime,timezone,timedelta
from carrier_cdn import apple_feed, integration
from carrier_cdn.os_labels import os_title, remember, release_title
from carrier_cdn.discovery import Discovery, _version_tuple, _by_product, _unambiguous, with_partial
from carrier_cdn.download_retry import check_read, firmware_download, ReadStopped
from carrier_cdn.index import entries, load_index
from carrier_cdn.paths import cdn_data_root
from carrier_cdn.provider import DynamicProvider
from carrier_cdn.util import board_component
from storage_safety import local_tree, private_file
from cs_packages import require, target, observe_ranges


def version_choice(item):
    channel=item.get("channel")
    parsed=release_title(item.get("version"),channel)
    build=item.get("build")
    if not parsed or not isinstance(build,str) or not re.fullmatch(r"[0-9]{1,3}[A-Z][0-9]{1,6}[a-z]?",build):
        return None
    version,label=parsed
    if channel!="local" and any(u.endswith(".zip") for u in item.get("urls",())):
        label+=" · OTA"
    return dict(label=label,version=version,build=build,channel=channel,released=item.get("released",""))


def _number(version):
    v=_version_tuple(version)
    return (v+(0,0,0,0))[:4]


def _package_number(text):
    """Display comparison only. entries() already validated the 1–7 components.
    Do not use the shorter OS version key, or rewrite an identifier/cache path.
    """
    parts = [int(x) for x in text.split(".")]
    while len(parts) > 1 and not parts[-1]:
        parts.pop()
    return tuple(parts)


def _catalog(data):
    versions={}
    resources={}
    for folder,row in entries(data):
        name=row["identifier"].removeprefix("com.apple.")
        version=str(row["version"])
        versions.setdefault(name,set()).add(version)
        resources.setdefault(name,[]).append((version,folder))
    return {k:" / ".join(sorted(v,key=lambda s:(_package_number(s),s))) for k,v in versions.items()},resources


def _file_sets(data,group):
    # Exact, local references only. No package fetch, trust decision, or use
    # of hashes supplied by a mutable cache index.
    from carrier_cdn.origin import expected
    result=[]
    for version,folder in group:
        value=expected(data["device"],data["build"],data["hardware"],folder)
        if value is None:
            return None
        result.append((_package_number(version),value))
    return sorted(result)


def compare(current,latest):
    after,right=_catalog(latest)
    before,left=_catalog(current) if current else ({},{})
    same_device=(current and current.get("device") and current.get("device")==latest.get("device")
        and current.get("build") and latest.get("build") and current.get("hardware")
        and current["hardware"].casefold()==str(latest.get("hardware","")).casefold())
    omissions={k.casefold() for k in latest.get("excluded",{})}
    previous={k.casefold() for k in (current or {}).get("excluded",{})}
    compared=unknown=0
    items=[]
    for name in sorted(set(before)|set(after),key=str.casefold):
        a,b=before.get(name,""),after.get(name,"")
        if not current:reason="catalog"
        elif ((omissions and any(k.casefold() in omissions for _,k in left.get(name,()))) or
              (previous and any(k.casefold() in previous for _,k in right.get(name,())))):
            reason="unresolved"
        elif not a:reason="added"
        elif not b:reason="absent"
        elif a == b or ({_package_number(v) for v,_ in left[name]} ==
                        {_package_number(v) for v,_ in right[name]}):
            # Keep each physical package in the evidence even when two rows
            # have the same display number. A missing reference stays unknown.
            old=_file_sets(current,left[name]) if same_device else None
            new=_file_sets(latest,right[name]) if old else None
            if old is None or new is None:
                unknown+=1
                continue
            compared+=1
            if old==new:
                continue
            reason="files"
        elif "/" not in a+b and _package_number(b)>_package_number(a):reason="newer"
        else:reason="changed"
        items.append(dict(name=name,old=a,new=b,state=reason))
    # Multiple bundles may share a display identifier. Verification covers
    # every physical bundle, comparisons group them by identifier.
    return dict(total=len(after),physicalTotal=len(latest["profiles"]),
                previous=len(before),compared=current is not None,items=items,
                filesCompared=compared,filesUnknown=unknown,
                excluded=sorted(latest.get("excluded",{})),previousExcluded=len(previous))


def _merged(records,official,*,stale_apple=False):
    records=_unambiguous(records)
    if official:
        # Official stable release supersedes an RC for exactly the same build.
        official=dict(official)
        rest=[]
        for r in records:
            if r["build"]==official["build"]:
                if _number(r["version"])==_number(official["version"]) and r.get("channel")=="stable":
                    official["released"]=r.get("released","")
            else:rest.append(r)
        records=[official,*rest]
    result={}
    for row in records:
        choice=version_choice(row)
        if choice:
            result.setdefault((choice["version"],choice["build"]),choice)
    ordered=sorted(result.values(),key=lambda x:x["build"])
    return sorted(ordered,key=lambda x:(_number(x["version"]),
        {"stable":2,"rc":1,"beta":0}.get(x["channel"],0),
        bool(not stale_apple and official and x["build"]==official["build"]),x["released"]),reverse=True)


def _include_local_catalogs(lists,models):
    # A user may still have the signed packages and catalog for a build absent
    # from today's directory. Only offer identifiers verified against the index.
    root=Path(os.environ.get('CARRIER_CDN_INDEX_ROOT') or cdn_data_root()/'indexes')
    if not local_tree(root) or not root.is_dir():return
    seen={m:{v['build']:v for v in rows} for m,rows in lists.items()}
    def candidates():
        for path in root.glob('iP*.json'):
            check_read()
            yield path
    for path in sorted(candidates()):
        check_read()
        fields=path.stem.split('_')
        if len(fields)!=3:continue
        product,build,board=fields
        if product not in models or board!=board_component(models[product]):continue
        if not re.fullmatch(r'[0-9]{1,3}[A-Z][0-9]{1,6}[a-z]?',build):continue
        try:
            if not private_file(path) or not path.is_file():continue
            known=seen.get(product,{}).get(build)
            if known is not None:
                # Only a scheduling hint. A known release never borrows a
                # version, label, compatibility or trust from a file name.
                known['inspectLocal']=True
                continue
            data=load_index(path,header_only=True)
            DynamicProvider._check_index(data,product,build,models[product])
            version=str(data['ios'])
            if not re.fullmatch(r'\d{1,3}(?:\.\d{1,3}){1,3}',version):continue
            row=version_choice(dict(version=version,build=build,channel='local'))
            if row:
                row['inspectLocal']=True
                lists.setdefault(product,[]).append(row)
                seen.setdefault(product,{})[build]=row
        except ReadStopped:raise
        except (OSError,ValueError,TypeError,KeyError,AttributeError,RecursionError):continue
    check_read()


def _history_rows(subset,m,read=None):
    if read is None:read=Discovery.records
    try:
        records=read(subset,m)
    except ReadStopped:raise
    except (ValueError,TypeError,KeyError,AttributeError,OverflowError):
        # A malformed row must not hide the rest of the model's history.
        records=[]
        for item in subset:
            check_read()
            try:records.extend(read([item],m))
            except ReadStopped:raise
            except (ValueError,TypeError,KeyError,AttributeError,OverflowError):continue
    return records


def version_lists(models,index,apple,*,stale_apple=False,only_stored=False,history_sizes=None,partial=None):
    """All compatible releases, RC and beta builds, keyed by exact ProductType."""
    lists={}
    additions=_by_product(partial,models) if partial else {}
    for m,subset in _by_product(index,models).items():
        check_read()
        item,earlier=apple_feed.for_model(apple,m)
        official=apple_feed.record(item,m)
        records=_history_rows(subset,m)
        if additions.get(m):records=with_partial(records,_history_rows(additions[m],m))
        if history_sizes is not None:
            # Neither a local index nor Apple's single current release says
            # anything about the completeness of the historical directory.
            history_sizes[m]=len({r["build"] for r in _unambiguous(records)})
        rows=_merged(records,official,stale_apple=stale_apple or earlier is not None)
        if rows:
            lists[m]=rows
            remember(m,rows)
    if only_stored:
        # A build mentioned in a directory is not necessarily on disk. A
        # matching header is a menu hint only; opening revalidates the index.
        stored={}
        try:_include_local_catalogs(stored,models)
        except ReadStopped:raise
        except (OSError,ValueError):pass
        for product,rows in stored.items():
            described={(x['build'],x['version']):x for x in lists.get(product,())}
            actual=[dict(described.get((r['build'],r['version']),r),inspectLocal=True) for r in rows]
            stored[product]=sorted(actual,key=lambda r:(_version_tuple(r['version']),r['released'],r['build']),reverse=True)
        return stored
    try:_include_local_catalogs(lists,models)
    except ReadStopped:raise
    except (OSError,ValueError):pass
    return lists


def cached_versions(models,*,only_stored=False):
    """The startup path never opens the network or walks the package payloads."""
    if not models:return {}
    check_read()
    root=Path(os.environ.get('CARRIER_CDN_METADATA_ROOT') or cdn_data_root()/'metadata')
    index,apple=[],{}
    try:
        if local_tree(root) and root.is_dir():
            directory=Discovery(root)
            apple,_=apple_feed.cached(directory)
            if directory.index_path.is_file():index=directory.load(offline=True)
    except ReadStopped:raise
    except (OSError,ValueError,TypeError,KeyError,AttributeError,RecursionError):pass
    return version_lists(models,index,apple,stale_apple=True,only_stored=only_stored)


def _is_new(candidate,base,options,*,official_live=False):
    if not base or candidate["build"]==base["build"]:return False
    if _number(candidate["version"])!=_number(base["version"]):
        return _number(candidate["version"])>_number(base["version"])
    # A reissue can have the same marketing version. Use actual dates or
    # a confirmed channel transition, never lexicographic build ordering.
    old=next((x for x in options if x["build"]==base["build"]),None)
    ranks={"stable":3,"rc":2,"beta":1}
    if old and ranks.get(candidate["channel"],0)<ranks.get(old["channel"],0):
        return False
    if official_live and old and candidate["channel"]=="stable" and old["channel"]=="stable":
        if not (old["released"] and candidate["released"]):return True
    return bool(old and ((candidate["released"] and old["released"] and candidate["released"]>old["released"])
             or (candidate["channel"]=="stable" and old["channel"] in ("rc","beta"))))


def bulletin(engine,args,req):
    model=args.get("product")
    models=dict(engine.device_models())
    require(model in models,"Выберите модель устройства.")
    base=target(engine,{"target":args["baseline"]},local=True) if args.get("baseline") else None
    require(not base or base["product"]==model,"Выбраны разные модели устройств.")
    offline=integration.provider().offline
    force=args.get("force") is True
    previews=args.get("preview") is True
    betas=args.get("betas") is True
    d=Discovery()
    with firmware_download(req.stopped,req.log):
        label="Проверяем новые выпуски iPadOS" if model.startswith("iPad") else "Проверяем новые выпуски iOS"
        req.meter("versions",0,0,"Читаем сохранённый список выпусков" if offline else label,force=True)
        apple,when,apple_state=apple_feed.lookup(d,force=force,offline=offline)
        volatile=apple_state=="memory"
        item,earlier=apple_feed.for_model(apple,model)
        current_response=apple_state=="live"
        if earlier is not None:
            apple_state,when="offline",earlier
        official=apple_feed.record(item,model)
        check_read()
        # A compact Apple list can arrive minutes before the full version
        # directory. Only expose verified menu fields for models in this
        # response. Comparisons and transfers still require the final result.
        if current_response and args.get("earlyList") is True:
            stable={}
            for product in models:
                current=apple_feed.record(apple.get(product),product)
                if current and (choice:=version_choice(current)):
                    stable[product]=choice
            if stable:
                req.send("progress",phase="versions",done=0,total=0,bytes=0,
                         label="Получаем историю выпусков",stableBuilds=stable)
                check_read()
        prior=d.checked_at()
        recent=bool(prior and datetime.now(timezone.utc)-prior<timedelta(hours=1))
        saved=offline or (recent and not force)
        db=[];directory=[]
        checked_rows=[]
        db_state="offline"
        try:
            # Checking for a new build is an explicit refresh, even if a
            # copy has already been saved earlier on the same day.
            if saved and prior:
                try:db=d.read_at(prior)
                except ReadStopped:raise
                except (ValueError,OSError):
                    recent=False
                    db=d.load(offline=offline)
            else:
                db=d.load(offline=saved)
            directory=_history_rows(db,model,d.records)
            checked_rows=directory
            if d.partial:
                directory=with_partial(directory,_history_rows(d.partial,model,d.records))
            db_state="live" if d.checked else ("recent" if recent and not force and not offline else "offline")
            if d.transient:db_state="memory"
        except ReadStopped:raise
        except (ValueError,OSError,KeyError,TypeError):
            if d.index_path.is_file():
                try:
                    db=d.load(offline=True)
                    directory=_history_rows(db,model,d.records)
                    checked_rows=directory
                except (ValueError,OSError,KeyError,TypeError):pass
        check_read()
        # A saved Apple listing proves availability at its timestamp, not
        # that it supersedes a dated reissue. Keep both in the picker.
        stale_apple=apple_state!="live"
        choices=_merged(directory,official,stale_apple=stale_apple)
        remember(model,choices)
        history_sizes={}
        tables=version_lists(models,db,apple,stale_apple=not current_response,
                             history_sizes=history_sizes,partial=d.partial) if args.get('allModels') is True else None
        require(choices or tables,"На компьютере ещё нет списка выпусков. Чтобы получить его, нужен интернет." if offline else
                "Не удалось получить список выпусков. Проверьте доступ к itunes.apple.com и raw.githubusercontent.com.")
        # On the first run Discovery has no previous file to compare to. Use
        # the same large-drop test against the client's bundled history. It
        # may withhold a completeness claim, never confer trust on a release.
        known=args.get('historySizes')
        incomplete=[]
        if isinstance(known,dict) and db_state!="offline":
            incomplete=[m for m,n in history_sizes.items()
                        if type(known.get(m)) is int and 3<=known[m]<=100000 and n*2<known[m]]
            if model in incomplete:
                db_state="offline"
        # Downloads always contains every build. These settings govern only
        # which channels can trigger a release notice or a catalog comparison.
        allowed={"stable"}
        if previews:allowed.add("rc")
        if betas:allowed.add("beta")
        latest=next((q for q in choices if q["channel"] in allowed),None)
        def exact(record):
            return (latest and record and latest["build"]==record["build"] and
                    _version_tuple(latest["version"])==_version_tuple(record["version"]) and
                    latest["channel"]==record["channel"])
        # A display tie-breaker is never evidence that one of two releases
        # published on the same day should drive an unattended transfer.
        ambiguous=bool(latest and not (apple_state=="live" and exact(official)) and any(
            row["build"]!=latest["build"] and row["channel"]==latest["channel"]
            and _number(row["version"])==_number(latest["version"])
            and row["released"]==latest["released"] for row in choices))
        if ambiguous:latest=None
        same=exact(official)
        from_history=bool(latest and any(exact(v) for v in _unambiguous(checked_rows)))
        # A check date belongs to the displayed build. An unrelated model's
        # refresh or an unsaved partial addition is never its timestamp.
        stamps=[]
        if same and when is not None and not volatile:
            stamps.append(when)
        if from_history and not d.transient and (archive_time:=d.checked_at()) is not None:
            stamps.append(archive_time)
        fresh=bool((same and apple_state!="offline") or (db_state!="offline" and from_history))
        if offline or volatile or d.transient or (previews or betas) and db_state=="offline":fresh=False
        if offline:
            note="Автономный режим. Показаны сохранённые данные. Новые выпуски не проверялись."
        elif ambiguous:
            note="В один день вышло несколько сборок одной версии. Выберите нужную в «Загрузках». Автозагрузка пропущена."
        elif d.partial or model in incomplete:
            note="Из AppleDB пришёл неполный список. Добавили доступные выпуски к сохранённым. Обновите список позже."
        elif not fresh:note="Показаны сохранённые данные. Проверить новые выпуски в сети не удалось."
        elif not official or apple_state=="offline":note="Список получен из AppleDB. Прямой каталог Apple недоступен."
        elif db_state=="offline":note="Apple ответила. История версий AppleDB сейчас недоступна."
        else:note=""
        if volatile or d.transient:
            note="Не удалось полностью сохранить список выпусков. Проверьте свободное место и доступ к папке Data. Обновите список перед скачиванием."
        return dict(product=model,hardware=models[model],latest=latest,versions=choices,
            **({'versionLists':tables} if tables is not None else {}),
            **({'incompleteModels':incomplete} if incomplete else {}),
            fresh=fresh,newer=bool(fresh and latest and _is_new(latest,base,choices,official_live=bool(same and apple_state=="live"))),warning=note,
            checked=max(stamps).isoformat() if stamps else "",
            apple="memory" if volatile else apple_state if official else "missing",
            archive=db_state,official=bool(same),baseline=base)


def _suggest(provider,existing,latest,favorites):
    """Only real Apple packages for this exact board. Never mirror full catalogs."""
    from cs_packages import public_id
    from carrier_cdn.index import profile_rows
    from collections import Counter
    check_read()
    if not isinstance(favorites,list) or len(favorites)>2000:
        return [],False
    # Match the case-insensitive star shown by the Windows client. Do not
    # transliterate legacy names or guess between two possible packages.
    priority={x.upper() for x in favorites if type(x) is str and x.isascii() and 0<len(x)<=160}
    extra=set()
    limit=12
    device,build,board=latest['device'],latest['build'],latest['hardware']
    cache=provider.cache
    def exists(data,entry):
        try:
            from carrier_cdn.util import build_component,bundle_component,version_component,device_component
            path=(cache.root/device_component(device)/build_component(data['build'])/board_component(board)/
                  version_component(entry['version'])/(bundle_component(entry['bundle'])+'.entry'))
            return path.is_dir()
        except (OSError,ValueError,TypeError,KeyError):
            return False
    if existing and existing['build']!=build and existing['device']==device and existing['hardware']==board:
        saved=[]
        for _,entry in entries(existing):
            check_read()
            if exists(existing,entry):
                saved.append(entry)
                # Beyond the limit we only keep explicit favorites. No
                # reason to stat the rest of a large catalog on slow storage.
                if len(saved)>limit:
                    break
        if len(saved)<=limit:
            for row in saved:
                check_read()
                try:
                    cache.get(device,existing['build'],row['version'],row['bundle'],row['identifier'],hardware=board)
                    extra.add(row['identifier'].removeprefix('com.apple.'))
                except ReadStopped:
                    raise
                except (ValueError,OSError,KeyError,TypeError):
                    continue
    else:
        saved=[]
    check_read()
    if not (priority or extra):
        return [],len(saved)>limit
    from storage_safety import automatic_allowed,manual_only
    excluded=manual_only(cache.root)
    rows=profile_rows(latest,None)
    names=Counter(r['identifier'].removeprefix('com.apple.').upper() for r in rows)
    pick=[]
    for row in rows:
        check_read()
        key=row['identifier'].removeprefix('com.apple.')
        normalized=key.upper()
        starred=key.isascii() and normalized in priority
        if (starred or key in extra) and names[normalized]==1 and automatic_allowed(excluded,row['cdn']):
            pick.append((not starred,key,row))
    # Never turn a full old cache into hundreds of automatic transfers.
    if len(pick)>limit:
        pick=[p for p in pick if not p[0]]
        if len(pick)>limit:
            return [],True
        truncated=True
    else:
        truncated=len(saved)>limit
    # A directory is only a fast pre-filter. A failed transfer or a broken
    # metadata file can leave an empty or damaged entry. Only skip packages
    # that still pass the ordinary cache read, including the board and hashes.
    # This never materializes a file and is bounded by the selection limit.
    missing=[]
    for _,_,row in sorted(pick):
        check_read()
        entry=row['cdn']
        if exists(latest,entry):
            try:
                cache.get(device,build,entry['version'],entry['bundle'],row['identifier'],hardware=board)
            except ReadStopped:
                raise
            except (ValueError,OSError,KeyError,TypeError):
                pass
            else:
                continue
        missing.append(public_id(row))
    check_read()
    return missing,truncated


def _history(p,old,new,req,watch=None,local_pair=False):
    """Compare two explicit catalogs. No release check, suggested transfers or USB."""
    require(old and old["build"]!=new["build"],"Выберите две разные сборки.")
    def read(selection,step):
        check_read()
        title=os_title(selection['product'],selection['build'],selection['version'])
        req.meter("catalog",step,2,"Каталог "+title,force=True)
        if local_pair:
            data=p.index_for(selection['product'],selection['build'],selection['hardware'])
            if data is not None:
                p._check_index(data,selection['product'],selection['build'],selection['hardware'],selection['version'])
            require(data,f"Каталог {title} не сохранён на этом компьютере.")
        else:
            data=p.ensure_index(selection['product'],selection['build'],selection['version'],selection['hardware'])
        require(data,f"Каталог {title} не сохранён на этом компьютере. Для загрузки нужен интернет." if p.offline else
                f"Каталог {title} не найден. Подключитесь к интернету и повторите сравнение.")
        return data
    before=read(old,0)
    after=read(new,1)
    check_read()
    result=compare(before,after)
    if watch:
        from cs_interests import focus
        result["watch"]=focus(p,before,after,watch)
    for data in (before,after):
        require(p.index_for(data['device'],data['build'],data['hardware']) is data,
                "Один из каталогов изменился. Повторите сравнение.")
    check_read()
    return dict(target=new,baseline=old,**result)


def changes(engine,args,req):
    new=target(engine,args)
    old=target(engine,{"target":args["baseline"]}) if args.get("baseline") else None
    if old:
        require(old["product"]==new["product"] and old["hardware"].casefold()==new["hardware"].casefold(),
                "Нельзя сравнить разные модели или платы.")
    p=integration.provider()
    with firmware_download(req.stopped,req.log),observe_ranges(req.received,getattr(req,"fragment",None)):
        if args.get("history") is True:
            return _history(p,old,new,req,args.get("watch"),args.get("localPair") is True)
        req.meter("catalog",0,0,"Проверяем пакеты "+os_title(new["product"],new["build"],new["version"]),force=True)
        latest=p.ensure_index(new["product"],new["build"],new["version"],new["hardware"])
        require(latest,"Нет проверенного каталога для этой сборки.")
        check_read()
        current=None
        if old:
            current=p.index_for(old["product"],old["build"],old["hardware"])
            if current is not None:
                p._check_index(current,old["product"],old["build"],old["hardware"],old["version"])
        from carrier_cdn.probe import report
        evidence=(p.assess_release(latest,force=args.get('force') is True)
                  if hasattr(p,'assess_release') else report(None))
        check_read()
        keys,large=[],False
        archive=[]
        from storage_safety import ManualStateError
        manual_only=False
        try:
            if args.get('autoPackages') is True and not p.offline:
                if evidence['state'] in ('ready','ota','rotated','adapted'):
                    keys,large=_suggest(p,current,latest,args.get('favorites',[]))
                    if keys and evidence.get('unverifiedBundles'):
                        from cs_packages import public_id
                        from carrier_cdn.index import profile_rows
                        invalid=set(evidence['unverifiedBundles'])
                        denied={public_id(r) for r in profile_rows(latest,None) if r['cdn']['bundle'] in invalid}
                        keys=[k for k in keys if k not in denied]
                elif (evidence['state'] in ('format','unconfirmed')
                      and evidence.get('total')==len(latest['profiles'])):
                    # The only automatic fallback is an inert separate ZIP. It is
                    # never a cache hit, authorized installation or recovery input.
                    archive,large=_suggest(p,current,latest,args.get('favorites',[]))
        except ManualStateError:
            manual_only=True
        check_read()
        delta=compare(current,latest)
        if args.get("watch"):
            from cs_interests import focus
            delta["watch"]=focus(p,current,latest,args.get("watch"))
            for data in (current,latest):
                if data is not None:
                    require(p.index_for(data["device"],data["build"],data["hardware"]) is data,
                            "Один из каталогов изменился. Повторите сравнение.")
        check_read()
        return dict(target=new,baseline=old,sigcheck=evidence,autoKeys=keys,manualOnly=manual_only,
                    archiveKeys=archive,largeSet=large,**delta)
