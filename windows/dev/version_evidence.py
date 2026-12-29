"""Reproduce the historical comparisons without reading user data.

Running without arguments only lists the required Apple catalogues. For each
listed identity, run once with --fetch ID --folder EMPTY_OR_EXISTING_FOLDER.
Use --combine --folder FOLDER --output NEW_FILE to verify and render the
result locally. No unverified entry, network access or copy of an installed
profile is substituted on failure. Only the compact result is distributed.
"""
import argparse
from collections import defaultdict
import hashlib
from pathlib import Path
import plistlib
import re
import zipfile

import guide_readings as guide
from field_atlas import (
    ROOT, ASSETS, checks, denied_for, firmware_download, origin, read,
    reference, roster, save, snapshot, targets, _verify_identity,
)
from profile_info import _FIELD_KEYS, _ROAM_ALTERNATE, describe, nested, profile_details
from carrier_cdn.discovery import valid_ota_url
from resurvey import audit

if not __debug__:
    raise RuntimeError("Run with verification enabled")


def samples():
    """Only omitted fields on genuine, unbundled guide rows can get context."""
    view, groups = guide.main()
    sources, _, known = targets()
    firmwares = dict(roster())
    atlas = read(ASSETS / "FieldAtlas.json")
    indexed = {m["target"]["product"]+"/"+m["target"]["build"]:m for m in atlas["sets"]}
    scope = defaultdict(set)
    wanted = defaultdict(set)
    seen = {}
    for group in groups:
        record = group["target"]
        key = guide.identity(record)
        product = record["product"]
        hw = record["hardware"].lower().removesuffix("ap")
        code = record["build"]
        board = product, hw
        scope[board].add(code)
        identity = "_".join((*board, code))
        assert identity in known and firmwares[identity][1:4] == (*board,code)
        files = snapshot.catalog(product,code,hw)
        entries = view["maps"][key]["indices"]
        for pos,(row,line) in enumerate(zip(group["files"],entries,strict=True)):
            if row["bundled"]:
                continue
            name = row["name"]
            for field,n in enumerate(line):
                if product.startswith("iPad") and field not in view["tablet"]:
                    continue
                if view["pool"][n][2] == "Omitted":
                    wanted[board,name].add(field)
            if identity not in sources:
                continue
            signature = files[name+".bundle"]
            role = atlas["kinds"][indexed[key]["indices"][pos]].split("|")[1]
            facts = {}
            for field,value in enumerate(row["values"]):
                if product.startswith("iPad") and field not in view["tablet"]:
                    continue
                if role[field] in "pb" and publishable(value):
                    alt = field==4 and view["pool"][line[field]][3].endswith("PreferredTechnologyInRoaming")
                    facts[field] = (value,role[field],alt)
            put(seen,(board,name,signature),(row["version"],facts))
    other = {k:v for k,v in firmwares.items() if k not in known and v[1:3] in scope}
    return view,scope,wanted,seen,other


def put(mapping, key, value):
    if mapping.setdefault(key,value)!=value:
        raise ValueError("Inconsistent readings on the same board")


def publishable(value):
    return (value.strip().casefold() not in ("","нет данных","не задано","не задан",
            "неизвестно","не указано","не указан","адрес скрыт","—") and
            len(value)<=210 and not re.search(r"[@<>{}\x00-\x1f]|[0-9]{7,}|://",value))


def plan(wanted,seen,other):
    """Cover new whole-bundle checksums separately for every model and board."""
    candidates = defaultdict(dict)
    for key,(_,product,board,code,_) in other.items():
        family = product,board
        group = snapshot.catalog(product,code,board)
        candidates[family][key] = {
            (name[:-7],stamp) for name,stamp in group.items()
            if (family,name[:-7]) in wanted and (family,name[:-7],stamp) not in seen}
    for family,batches in sorted(candidates.items()):
        remaining = set().union(*batches.values())
        while remaining:
            def priority(key):
                fresh = remaining & batches[key]
                return (len(fresh),not denied_for(key),not valid_ota_url(other[key][0]),
                        sum(len(wanted[family,n]) for n,_ in fresh),key)
            choice = max(batches,key=priority)
            remaining.difference_update(batches[choice])
            yield choice


def checked(files, product, board, code, name, stamp):
    """Recheck identity against the original local manifest before parsing."""
    if (reference.fingerprint(files)!=stamp or
            origin.witness(product,code,board,name,files)!=stamp or
            not checks.verify_apple_signatures(files)):
        raise ValueError("Unverified file in "+name)


def fetch(folder, key, details):
    """Explicit developer operation. Save only numbered members for replay."""
    url,product,board,code,version = details
    expected = snapshot.catalog(product,code,board)
    excluded = denied_for(key)
    if excluded:
        review = audit(key,details)
        assert set(review["errors"])==excluded and review["packages"].keys()==expected.keys()
    folder.mkdir(exist_ok=True)
    metadata = folder/(key+".json")
    if metadata.exists():
        raise FileExistsError(metadata)
    with firmware_download(lambda:False,lambda msg:None), \
         origin.apple_image(url,product,board.upper()+"AP",code,version,repeat=True) as (image,reader):
        data = image.index()
        assert (data["device"],data["hardware"],data["build"],data["ios"],data["source_url"]) == (
            product,board,code,version,url)
        assert data["profiles"].keys()==expected.keys() | excluded
        index = {}
        member = 0
        with zipfile.ZipFile(folder/(key+".zip"),"x",compression=zipfile.ZIP_DEFLATED) as raw:
            for name,stamp in sorted(expected.items()):
                files = image.reference_files(name) if reader is not None else image._tree[name]
                _verify_identity(files,data["profiles"][name])
                checked(files,product,board,code,name,stamp)
                refs = index[name] = {}
                for relative,contents in sorted(files.items()):
                    raw.writestr(str(member),contents)
                    refs[relative] = member
                    member += 1
        save(metadata,{"target":key,"fileIndex":index})


def typed(raw, product, board, view):
    values,facts = profile_details(raw,board,product)
    marks = facts["fieldBasis"].split("|")[1]
    result = {}
    lines = describe(values)
    assert len(marks)==31 and [k for k,_ in lines]==view["fields"]
    for field,(_,value) in enumerate(lines):
        if product.startswith("iPad") and field not in view["tablet"]:
            continue
        if marks[field] not in "pb" or not publishable(value):
            continue
        path = _FIELD_KEYS[field]
        if field==4 and not nested(values,*path) and nested(values,*_ROAM_ALTERNATE) is not None:
            path = _ROAM_ALTERNATE
        item = nested(values,*path)
        assert item is not None
        if field in (0,1,2,5,7,8,9,10,11,12,13,17,19,20,21,23,24):
            if type(item) is not bool:
                continue
            assert value==("Включено" if item else "Выключено")
        if field in (3,4):
            assert value==dict(wifi="Wi-Fi",ims="IMS",cellular="Сотовая сеть")[item.lower()]
        if field in (14,15,25):
            assert isinstance(item,list)
        result[field] = value,marks[field],path==_ROAM_ALTERNATE
    return result


def import_index(folder,key,details,seen,view):
    _,product,board,code,_ = details
    expected = snapshot.catalog(product,code,board)
    index = read(folder/(key+".json"))
    rows = index["fileIndex"]
    assert key==index["target"] and rows.keys()==expected.keys()
    assert not denied_for(key).intersection(expected)
    # No extraction, paths, credentials, filenames or version numbers from
    # the auxiliary JSON are trusted. Recalculate each name-sensitive digest.
    with zipfile.ZipFile(folder/(key+".zip")) as package:
        members = sorted(i for refs in rows.values() for i in refs.values())
        assert members==list(range(len(members))) and package.namelist()==list(map(str,members))
        assert sum(info.file_size for info in package.infolist())<=512*1024*1024
        for name,stamp in expected.items():
            raw = {f:package.read(str(i)) for f,i in rows[name].items()}
            checked(raw,product,board,code,name,stamp)
            identity = (product,board),name.removesuffix(".bundle"),stamp
            version = str(plistlib.loads(raw["Info.plist"])["CFBundleVersion"])
            if identity in seen:
                assert seen[identity][0]==version
            else:
                put(seen,identity,(version,typed(raw,product,board,view)))


def caption(product, release):
    system = "iPadOS" if product.startswith("iPad") else "iOS"
    edition = release["version"]
    label = release["label"].removesuffix(" · OTA").strip() or edition
    channel = release.get("channel","")
    if label.casefold() == (edition+" beta").casefold() and channel=="beta":
        label = edition+" beta 1"
    if label==edition and channel in ("rc","beta"):
        label += " RC" if channel=="rc" else " beta"
    return f"{system} {label} ({release['build']})"+(" · OTA" if release["label"].endswith(" · OTA") else "")


def visible(field, value):
    assert publishable(value)
    if field==30:
        # service_host has already rejected credentials, paths and opaque names.
        assert re.fullmatch(r"[a-z0-9.-]{2,110}",value) and "." in value
    if field==18:
        assert re.fullmatch(r"(?:По коду сети SIM|Задан в файле(?: · MCC [0-9]{3})?)",value)
    if field==26:
        return "Указан центр MMS"
    if field in (27,28):
        assert all(re.fullmatch(r"(?:Международный(?: \+[0-9]{1,3})?|Номер задан|Короткий номер)",x)
                   for x in value.split(" / "))
    if field in (14,15,25) and re.search(r"[^\w. /·,:+()-]",value):
        return "указан APN"
    return value


def coverage(versions, releases):
    count = len(releases)
    if not count:
        return ("Эта же модель · другие сборки",
                f"В остальных проверенных каталогах ({len(versions)}) нет подходящего проверенного пакета с этим именем.")
    def label(pair):
        code,version = pair
        return versions[code]+" · профиль "+version
    bounds = label(releases[-1])
    if count>1:
        bounds += " → "+label(releases[0])
    return ("Эта же модель · проверено других сборок — "+str(count),
            bounds+". Явного значения для сравнения не нашли.")


def detail(versions,count,points):
    lines = []
    used = set()
    for code,version,value,role,alternate in points:
        key = value,role,alternate
        if len(points)>3 and key in used:
            continue
        used.add(key)
        scope = "дополнение для платы" if role=="b" else "файл профиля"
        if alternate:
            scope += ", PreferredTechnologyInRoaming"
        lines.append(f"{versions[code]} · профиль {version} · {value} ({scope})")
    if len(points)>len(lines):
        lines.insert(0,"Последний пример каждого варианта" if len(lines)>1 else "Последний пример")
    lines.append("В выбранной сборке настройка может отличаться.")
    heading = (f"Эта же модель · параметр задан в {len(points)} из {count} других сборок" if count>1
               else "Эта же модель · параметр найден в другой сборке")
    return heading,"\n".join(lines)


def generate(view,scope,wanted,seen,other):
    builds = read(ASSETS/"Builds.json")
    notes = {}
    series = []
    def use(pair):
        title,body = pair
        assert title and body and len(title)<=112 and len(body)<=1200
        assert not re.search(r"нет данных|[0-9]{7,}|://|@|[<>{}]",title+body,re.I)
        return notes.setdefault(pair,len(notes))
    for family,bases in sorted(scope.items()):
        product,hw = family
        editions = {r["build"]:r for r in builds[product]}
        saved = defaultdict(list)
        observations = defaultdict(list)
        codes = [code for _,p,h,code,_ in other.values() if (p,h)==family]
        codes.sort(key=lambda code:(editions[code]["released"] or "0000-00-00",code),reverse=True)
        names = {code:caption(product,editions[code]) for code in codes}
        assert codes and not set(codes).intersection(bases)
        for code in codes:
            for bundle,stamp in snapshot.catalog(product,code,hw).items():
                name = bundle.removesuffix(".bundle")
                if (family,name) not in wanted:
                    continue
                version,current = seen[family,name,stamp]
                saved[name].append((code,version))
                for field in wanted[family,name].intersection(current):
                    value,role,alternate = current[field]
                    observations[name,field].append((code,version,visible(field,value),role,alternate))
        rows = {}
        for name in sorted(name for device,name in wanted if family==device):
            row = [use(coverage(names,saved[name]))]
            for field in sorted(wanted[family,name]):
                points = observations[name,field]
                if points:
                    assert len(points)<=len(saved[name])
                    row.extend([field,use(detail(names,len(saved[name]),points))])
            rows[name] = row
        series.append(dict(product=product,hardware=hw.upper()+"AP",scope=sorted(bases),builds=codes,rows=rows))
    signature = hashlib.sha256((ROOT/"engine/AppleCatalogs.zip").read_bytes()).hexdigest()
    return dict(schema=1,columns=view["fields"],notes=list(notes),series=series,source=signature)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--fetch")
    mode.add_argument("--combine",action="store_true")
    parser.add_argument("--folder",type=Path)
    parser.add_argument("--output",type=Path)
    args = parser.parse_args()
    view,scope,wanted,seen,other = samples()
    keys = list(plan(wanted,seen,other))
    if not args.fetch and not args.combine:
        print("\n".join(keys))
        return
    if args.folder is None:
        parser.error("--folder required")
    if args.fetch:
        if args.fetch not in keys:
            parser.error("Use an ID from the printed list")
        fetch(args.folder,args.fetch,other[args.fetch])
        return
    if args.output is None or args.output.exists():
        parser.error("Choose a new file via --output")
    for key in keys:
        import_index(args.folder,key,other[key],seen,view)
    save(args.output,generate(view,scope,wanted,seen,other))


if __name__=="__main__":
    main()
