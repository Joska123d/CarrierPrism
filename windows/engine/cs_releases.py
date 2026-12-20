"""Discover current versions at runtime. No device handle, installs or package downloads."""
import os
import re
from pathlib import Path
from datetime import datetime,timezone,timedelta
from carrier_cdn import apple_feed, integration
from carrier_cdn.os_labels import os_title, remember
from carrier_cdn.discovery import Discovery, _version_tuple, supported_ota_release, valid_ota_url
from carrier_cdn.download_retry import check_read, firmware_download, ReadStopped
from carrier_cdn.errors import DynamicError
from carrier_cdn.ipsw import observe_ranges
from carrier_cdn.index import entries, load_index
from carrier_cdn.paths import cdn_data_root
from carrier_cdn.provider import DynamicProvider
from carrier_cdn.util import board_component
from storage_safety import local_tree
from cs_packages import require, target


def version_choice(item):
    version=str(item["version"])
    if len(version)>90 or not version.isprintable():
        return None
    found=re.match(r"^\d+(?:\.\d+)*",version)
    if not found or int(found.group().split(".")[0])<18 or not re.fullmatch(r"\d+[A-Z]\d+[a-z]?",str(item["build"])):
        return None
    label=version+(" · OTA" if any(u.endswith(".zip") for u in item.get("urls",())) else "")
    return dict(label=label,version=found.group(),build=item["build"],channel=item.get("channel",""),released=item.get("released",""))


def _number(version):
    v=_version_tuple(version)
    return (v+(0,0,0,0))[:4]


def _catalog(data):
    versions={}
    for _,row in entries(data):
        name=row["identifier"].removeprefix("com.apple.")
        version=str(row["version"])
        versions.setdefault(name,set()).add(version)
    return {k:" / ".join(sorted(v,key=_number)) for k,v in versions.items()}


def compare(current,latest):
    after=_catalog(latest)
    before=_catalog(current) if current else {}
    items=[]
    for name in sorted(set(before)|set(after),key=str.casefold):
        a,b=before.get(name,""),after.get(name,"")
        if not current:reason="catalog"
        elif not a:reason="added"
        elif not b:reason="absent"
        elif a==b:continue
        elif "/" not in a+b and _number(b)>_number(a):reason="newer"
        else:reason="changed"
        items.append(dict(name=name,old=a,new=b,state=reason))
    return dict(total=len(after),previous=len(before),compared=current is not None,items=items,
                excluded=sorted(latest.get("excluded",{})))


def _merged(records,official):
    if official:
        # Official stable release supersedes an RC for exactly the same build.
        rest=[]
        for r in records:
            if r["build"]==official["build"] and _number(r["version"])==_number(official["version"]):
                if r.get("channel")=="stable":official["released"]=r.get("released","")
            else:rest.append(r)
        records=[official,*rest]
    result={}
    for row in records:
        choice=version_choice(row)
        if choice:
            result.setdefault((choice["version"],choice["build"]),choice)
    return sorted(result.values(),key=lambda x:(_number(x["version"]),
        {"stable":2,"rc":1,"beta":0}.get(x["channel"],0),
        bool(official and x["build"]==official["build"]),x["released"]),reverse=True)


def _by_product(index,products):
    """Partition the shared directory once. Discovery still validates all download links."""
    groups={device:[] for device in products}
    for row in index:
        if not isinstance(row,dict) or row.get('osStr') not in ('iOS','iPadOS'):continue
        ver=str(row.get('version',''))
        if len(ver)>90 or not ver.isprintable() or _version_tuple(ver)<(18,):continue
        sources=row.get('sources',[])
        if not isinstance(sources,list):continue
        devices=set()
        def include(seq):
            if isinstance(seq,list):devices.update(m for m in seq if isinstance(m,str) and m in groups)
        hints=row.get('devices')
        if isinstance(hints,dict) and supported_ota_release(ver,row.get('build')):
            candidates=row.get('deviceMap')
            if isinstance(candidates,list):
                devices.update(k for k in candidates if isinstance(k,str) and k in groups
                               and isinstance(hints.get(k),dict) and valid_ota_url(hints[k].get('ota')))
        for src in sources:
            if isinstance(src,dict) and src.get('type')=='ipsw':include(src.get('deviceMap'))
        for m in devices:groups[m].append(row)
    return groups


def _include_local_catalogs(lists,models):
    # A user may still have the signed packages and catalog for a build absent
    # from today's directory. Only offer identifiers verified against the index.
    root=Path(os.environ.get('CARRIER_CDN_INDEX_ROOT') or cdn_data_root()/'indexes')
    if not local_tree(root) or not root.is_dir():return
    seen={m:{v['build'] for v in rows} for m,rows in lists.items()}
    for path in sorted(root.glob('iP*.json')):
        fields=path.stem.split('_')
        if len(fields)!=3:continue
        product,build,board=fields
        if product not in models or board!=board_component(models[product]):continue
        if build in seen.get(product,()) or not re.fullmatch(r'\d+[A-Z]\d+[a-z]?',build):continue
        try:
            data=load_index(path)
            DynamicProvider._check_index(data,product,build,models[product])
            version=str(data['ios'])
            if not re.fullmatch(r'\d{1,3}(?:\.\d{1,3}){1,3}',version):continue
            row=version_choice(dict(version=version,build=build,channel='local'))
            if row:
                lists.setdefault(product,[]).append(row)
                seen.setdefault(product,set()).add(build)
        except (OSError,ValueError,TypeError,KeyError,AttributeError,RecursionError):continue


def version_lists(models,index,apple,*,stale_apple=False):
    """All compatible releases, RC and beta builds, keyed by exact ProductType."""
    lists={}
    for m,subset in _by_product(index,models).items():
        check_read()
        official=apple_feed.record(apple.get(m),m)
        try:
            records=Discovery.records(subset,m)
        except (ValueError,TypeError,KeyError,AttributeError,OverflowError):
            # A malformed row must not hide the rest of the model's history.
            records=[]
            for item in subset:
                try:records.extend(Discovery.records([item],m))
                except (ValueError,TypeError,KeyError,AttributeError,OverflowError):continue
        if stale_apple and official and _reissued(official,records):official=None
        rows=_merged(records,official)
        if rows:
            lists[m]=rows
            remember(m,rows)
    try:_include_local_catalogs(lists,models)
    except (OSError,ValueError):pass
    return lists


def cached_versions(models):
    """The startup path never opens the network or walks the package payloads."""
    if not models:return {}
    root=Path(os.environ.get('CARRIER_CDN_METADATA_ROOT') or cdn_data_root()/'metadata')
    index,apple=[],{}
    try:
        if local_tree(root) and root.is_dir():
            directory=Discovery(root)
            apple,_=apple_feed.cached(directory)
            if directory.index_path.is_file():index=directory.load(offline=True)
    except (OSError,ValueError,TypeError,KeyError,AttributeError,RecursionError):pass
    return version_lists(models,index,apple)


def _reissued(official,directory):
    return any(r['channel']=='stable' and r['build']!=official['build'] and
               _number(r['version'])==_number(official['version']) for r in directory)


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
    base=target(engine,{"target":args["baseline"]}) if args.get("baseline") else None
    require(not base or base["product"]==model,"Выбраны разные модели устройств.")
    offline=integration.provider().offline
    force=args.get("force") is True
    previews=args.get("preview") is True
    betas=args.get("betas") is True
    d=Discovery()
    with firmware_download(req.stopped,req.log):
        req.meter("versions",0,0,"Проверяем новые выпуски iPadOS" if model.startswith("iPad") else "Проверяем новые выпуски iOS",force=True)
        apple,when,apple_state=apple_feed.lookup(d,force=force,offline=offline)
        official=apple_feed.record(apple.get(model),model)
        check_read()
        prior=d.checked_at()
        recent=bool(prior and datetime.now(timezone.utc)-prior<timedelta(hours=1))
        saved=offline or (recent and not force)
        db=[];directory=[]
        db_state="offline"
        try:
            # Checking for a new build is an explicit refresh, even if a
            # copy has already been saved earlier on the same day.
            db=d.load(offline=saved)
            directory=d.records(db,model)
            db_state="live" if d.checked else ("recent" if recent and not force and not offline else "offline")
        except ReadStopped:raise
        except (ValueError,OSError,KeyError,TypeError):
            if d.index_path.is_file():
                try:
                    db=d.load(offline=True)
                    directory=d.records(db,model)
                except (ValueError,OSError,KeyError,TypeError):pass
        check_read()
        # Use the same rule for a fresh directory and its one-hour copy. A
        # failed Apple request must not revert a known reissue on a second launch.
        stale_apple=apple_state=="offline" and db_state in ("live","recent")
        if stale_apple and official and _reissued(official,directory):
            official=None
        choices=_merged(directory,official)
        remember(model,choices)
        tables=version_lists(models,db,apple,stale_apple=stale_apple) if args.get('allModels') is True else None
        require(choices or tables,"Не удалось получить список выпусков. Проверьте доступ к itunes.apple.com и raw.githubusercontent.com.")
        # Refresh keys are not inferred from a cached date after a failed request.
        stamps=[t for t in (when if official else None,d.checked_at()) if t is not None]
        # Downloads always contains every build. These settings govern only
        # which channels can trigger a release notice or a catalog comparison.
        allowed={"stable"}
        if previews:allowed.add("rc")
        if betas:allowed.add("beta")
        latest=next((q for q in choices if q["channel"] in allowed),None)
        same=latest and official and latest["build"]==official["build"]
        fresh=bool(latest and ((same and apple_state!="offline") or
                   (db_state!="offline" and any(v["build"]==latest["build"] for v in directory))))
        if (previews or betas) and db_state=="offline":fresh=False
        if not fresh:note="Показаны сохранённые данные. Проверить новые выпуски в сети не удалось."
        elif not official or apple_state=="offline":note="Список получен из AppleDB. Прямой каталог Apple недоступен."
        elif db_state=="offline":note="Apple ответила. История версий AppleDB сейчас недоступна."
        else:note=""
        return dict(product=model,hardware=models[model],latest=latest,versions=choices,
            **({'versionLists':tables} if tables is not None else {}),
            fresh=fresh,newer=bool(fresh and latest and _is_new(latest,base,choices,official_live=bool(same and apple_state=="live"))),warning=note,
            checked=((when if same and apple_state!="offline" else d.checked_at()) or max(stamps)).isoformat() if stamps else "",apple=apple_state if official else "missing",
            archive=db_state,official=bool(same),baseline=base)


def _suggest(provider,existing,latest,favorites):
    """Only real Apple packages for this exact board. Never mirror full catalogs."""
    from cs_packages import public_id
    from carrier_cdn.index import profile_rows
    from collections import Counter
    if not isinstance(favorites,list) or len(favorites)>2000:
        return [],False
    priority={x for x in favorites if isinstance(x,str) and 0<len(x)<=160}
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
        saved=[r for _,r in entries(existing) if exists(existing,r)]
        if len(saved)<=limit:
            for row in saved:
                check_read()
                try:
                    cache.get(device,existing['build'],row['version'],row['bundle'],row['identifier'],hardware=board)
                    extra.add(row['identifier'].removeprefix('com.apple.'))
                except (ValueError,OSError,KeyError,TypeError):
                    continue
    else:
        saved=[]
    if not (priority or extra):
        return [],len(saved)>limit
    rows=profile_rows(latest,None)
    names=Counter(r['identifier'] for r in rows)
    pick=[]
    for row in rows:
        key=row['identifier'].removeprefix('com.apple.')
        if (key in priority or key in extra) and names[row['identifier']]==1:
            pick.append((key not in priority,key,row))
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
            except (ValueError,OSError,KeyError,TypeError):
                pass
            else:
                continue
        missing.append(public_id(row))
    return missing,truncated


def changes(engine,args,req):
    new=target(engine,args)
    old=target(engine,{"target":args["baseline"]}) if args.get("baseline") else None
    if old:
        require(old["product"]==new["product"] and old["hardware"].casefold()==new["hardware"].casefold(),
                "Нельзя сравнить разные модели или платы.")
    p=integration.provider()
    with firmware_download(req.stopped,req.log),observe_ranges(req.received):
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
        if args.get('autoPackages') is True:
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
        return dict(target=new,baseline=old,sigcheck=evidence,autoKeys=keys,
                    archiveKeys=archive,largeSet=large,**compare(current,latest))
