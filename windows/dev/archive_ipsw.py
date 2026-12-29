"""Read the documented, separate display context for an exact release.
Reads only Apple's official source using the existing firmware reader. The
result has no installation role. Never fold these values into a profile.
"""
import stat
from field_atlas import ASSETS, read, roster, snapshot, origin, firmware_download, denied_for
from carrier_semantics import _merge, _board_sources
from carrier_cdn import catalog_facts as osfacts
from carrier_cdn.discovery import valid_ota_url
from carrier_cdn.download_retry import check_read
from profile_info import _FIELD_KEYS, _ROAM_ALTERNATE, nested


if not __debug__:
    raise RuntimeError("Run with verification enabled")


def flags(settings, keys):
    result = []
    for path in keys:
        value = nested(settings, *path.split("."))
        assert value is None or type(value) is bool
        result.append("." if value is None else "+" if value else "-")
    return "".join(result)


def apns(items, depth=0):
    assert isinstance(items, list) and depth<10
    for part in items:
        assert isinstance(part, dict)
        if "configuration" in part:
            yield from apns(part["configuration"], depth+1)
        if "type-mask" in part:
            assert type(part["type-mask"]) is int
            yield part["type-mask"], part.get("apn")=="ims"


def presence(settings):
    # For APNs, check the service role bit instead of just the array.
    roles = {14: 1, 15: 16, 25: 4}
    declared = set(apns(settings.get("apns", [])))
    seen = []
    for i,path in enumerate(_FIELD_KEYS):
        if i in roles:
            found = any(mask & roles[i] for mask,_ in declared)
        else:
            found = nested(settings, *path) is not None
            if i==4 and not found:
                found = nested(settings, *_ROAM_ALTERNATE) is not None
        seen.append("+" if found else "-")
    return "".join(seen), (131072,True) in declared


def country_names(image, root):
    directory = image._volume.get_file_entry_by_path(root)
    assert directory is not None and stat.S_ISDIR(directory.get_file_mode())
    count = directory.get_number_of_sub_file_entries()
    assert 0<count<2048
    names = set()
    for i in range(count):
        item = directory.get_sub_file_entry(i)
        name = item.get_name()
        if isinstance(name,str) and name.endswith(".bundle") and stat.S_ISDIR(item.get_file_mode()):
            assert len(name)<120 and "/" not in name and "\\" not in name and name not in names
            names.add(name)
    assert {"Russia.bundle","Belarus.bundle"}<=names
    return sorted(names)


def folder(image, root, name, board):
    sub = image._volume.get_file_entry_by_path(root+"/"+name)
    assert sub is not None and stat.S_ISDIR(sub.get_file_mode())
    count = sub.get_number_of_sub_file_entries()
    assert 0<=count<=2048
    parts = {}
    for i in range(count):
        item = sub.get_sub_file_entry(i)
        label = item.get_name()
        if not isinstance(label,str) or not stat.S_ISREG(item.get_file_mode()):
            continue
        if label!="carrier.plist" and not _board_sources({label:0},board)[1]:
            continue
        assert label not in parts and len(parts)<16
        parts[label]=image._plist(item)
    settings = parts.pop("carrier.plist")
    for item in sorted(parts):
        settings = _merge(settings, parts[item])
    return settings


def scan(image, info, board, excluded):
    meta = read(ASSETS/"SystemEvidence.json")
    kind = "iPad" if info["device"].startswith("iPad") else "iPhone"
    root = "/System/Library/CountryBundles/" + kind
    # Keep both the storage container and directory alive with their objects.
    container, directory = image.carrier_directory()
    names = country_names(image, root)
    assert excluded.isdisjoint(["Default.bundle",*names])
    rows = {}
    for name in ["Default.bundle",*names]:
        check_read(network=True)
        base = image.carrier_path if name=="Default.bundle" else root
        cfg = folder(image, base, name, board)
        present, ims = presence(cfg)
        policy = osfacts.encode_layer(cfg)
        assert all(p=="-" or present[i]=="+" for i,p in enumerate(policy))
        rows[name] = dict(present=present, ims=ims, policy=policy,
            extra=flags(cfg,meta["keys"] if name=="Default.bundle" else meta["additional"]))
    return rows


def inspect(key):
    url, device, board, code, version = dict(roster())[key]
    catalog = snapshot.catalog(device,code,board)
    excluded = denied_for(key)
    assert not valid_ota_url(url) and catalog and excluded.isdisjoint(catalog)
    # The published iPadOS 18.2 beta 2 survey omits one rejected package.
    # Only the separate OS defaults and country files may be read here.
    if excluded:
        from partial_survey import TARGET
        assert key==TARGET and excluded=={"MySIM.bundle"} and len(catalog)==304
    target = dict(device=device,hardware=board.upper()+"AP",build=code,ios=version,source_url=url)
    with firmware_download(lambda:False,lambda msg:None), \
         origin.apple_image(url,device,target["hardware"],code,version,repeat=True) as (image,reader):
        assert reader.url==url
        manifest=image.manifest
        assert (manifest["device"],manifest["version"],manifest["build"],manifest["url"])==(device,version,code,url)
        assert osfacts.board_component(manifest["hardware"])==board
        layers = scan(image, target, board, excluded)
        names = ("Default.bundle","Russia.bundle","Belarus.bundle")
        policy = "|".join(layers[k]["policy"] for k in names)
        assert len(policy)==95 and osfacts.read_layers(image,target)==policy
        return dict(key=key, policy=policy, layers=layers, size=reader.transferred, requests=reader.requests)
