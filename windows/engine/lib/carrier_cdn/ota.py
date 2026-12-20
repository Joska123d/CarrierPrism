"""Read-only, exact-build fallback for supported full Apple OTA ZIPs."""
from functools import lru_cache
import plistlib
from pathlib import Path
import re
from .tablets import TABLETS, supported_product
from .discovery import valid_ota_url, supported_ota_release
from .errors import IntegrityError, SignatureError
from .download_retry import check_read
from .ota_archive import collect, member, MiB
from .util import board_component, require, safe_child


def _plist(data):
    require(0<len(data)<=4*MiB, "Unexpected OTA plist size")
    result=plistlib.loads(data)
    require(isinstance(result,dict), "Invalid OTA plist")
    return result


def confirm_target(archive, device, hardware, build, version):
    from .reference import _PHONE_BOARDS
    phones=dict(_PHONE_BOARDS)
    require(supported_product(device) and (device in TABLETS or device in phones) and
            isinstance(version,str) and " " not in version and
            supported_ota_release(version,build),"Unsupported OTA request")
    names=archive.namelist()
    require(len(names)<=5000 and len(set(names))==len(names),"Duplicate OTA ZIP member")
    board=board_component(hardware)
    if device in TABLETS:
        require(board==board_component(TABLETS[device][0]),"Unsupported iPad hardware")
    else:
        require(board==board_component(phones[device]),"Unsupported iPhone hardware")
    top=_plist(member(archive,"Info.plist",MiB)).get("MobileAssetProperties",{})
    item=_plist(member(archive,"AssetData/Info.plist",MiB))
    manifest=_plist(member(archive,"AssetData/boot/BuildManifest.plist",4*MiB))
    require(isinstance(top,dict) and top.get("Build")==item.get("Build")==manifest.get("ProductBuildVersion")==build,
            "OTA BuildVersion mismatch")
    require(top.get("OSVersion") in (version,"9.9."+version) and
            item.get("ProductVersion")==manifest.get("ProductVersion")==version, "OTA ProductVersion mismatch")
    require(not any(meta.get(f) for meta in (top,item,manifest) for f in
                    ("PrerequisiteBuild","PrerequisiteOSVersion","PrerequisiteProductBuildVersion")),
            "Delta OTA update is unsupported")
    products=top.get("SupportedDevices")
    boards=top.get("SupportedDeviceModels")
    if device in TABLETS:
        # A full iPadOS OTA can cover several Wi-Fi and Cellular variants.
        # The two scalar hints in AssetData/Info.plist can describe different
        # members of the group. Match the complete inventories, the fixed
        # ProductType-to-board mapping above and the unique update identity.
        require(isinstance(products,list) and 1<=len(products)<=32 and
                all(isinstance(p,str) and re.fullmatch(r"iPad[0-9]{1,3},[0-9]{1,3}",p) for p in products)
                and len(set(products))==len(products) and device in products
                and manifest.get("SupportedProductTypes")==products
                and item.get("DeviceClass")=="iPad" and item.get("ProductType") in products,
                "OTA ProductType mismatch")
        require(isinstance(boards,list) and len(boards)==len(products),"OTA hardware mismatch")
        available={board_component(v) for v in boards}
        require(len(available)==len(products) and board in available
                and board_component(item.get("HardwareModel")) in available
                and all(board_component(TABLETS[p][0]) in available for p in products if p in TABLETS),
                "OTA hardware mismatch")
    else:
        # Some Apple archives are shared by e.g. iPhone 12 and 12 Pro.
        # A scalar value can describe either member. Account for every
        # ProductType and board and require the selected update identity.
        require(isinstance(products,list) and 1<=len(products)<=32 and
                all(isinstance(p,str) and p in phones for p in products) and
                len(set(products))==len(products) and device in products and
                item.get("ProductType") in products and item.get("DeviceClass")=="iPhone" and
                manifest.get("SupportedProductTypes")==products,"OTA ProductType mismatch")
        require(isinstance(boards,list) and len(boards)==len(products),"OTA hardware mismatch")
        available={board_component(v) for v in boards}
        require(len(available)==len(products) and board in available and
                board_component(item.get("HardwareModel")) in available and
                {board_component(phones[p]) for p in products}==available,
                "OTA hardware mismatch")
    identities=manifest.get("BuildIdentities")
    require(isinstance(identities,list) and 0<len(identities)<=128,"No OTA update identity")
    match=[h for identity in identities if isinstance(identity,dict)
           and isinstance(h:=identity.get("Info"),dict) and h.get("RestoreBehavior")=="Update"
           and board_component(h.get("DeviceClass"))==board]
    require(len(match)==1,"No unique OTA identity")
    identity=match[0]
    require(identity.get("BuildNumber",build)==build,"OTA update identity mismatch")
    # Beta payloads label the same update as Developer rather than Customer.
    # Require consistent public beta metadata and an explicit board build.
    if identity.get("Variant")=="Developer Software Update":
        require(top.get("ReleaseType")=="Beta" and top.get("OSVersion")=="9.9."+version
                and identity.get("BuildNumber")==build and build[-1].islower(),
                "Unconfirmed beta OTA identity")
    else:
        require(identity.get("Variant")=="Customer Software Update","Unknown OTA identity")


def _index(directory, files,*,identity=None):
    from tools.build_selector_ipcc import verify_apple_signatures, signature_group, BuildError
    aliases={k:v for k,v in directory.items() if isinstance(v,str)}
    groups={k:{} for k,v in directory.items() if v is None and "/" not in k}
    require(groups and len(groups)<=5000 and len(set(k.casefold() for k in files))==len(files),
            "Ambiguous OTA files")
    for path,buf in files.items():
        name,sub=path.split("/",1)
        require(name in groups,"Missing OTA carrier folder")
        groups[name][sub]=buf
    rows={}
    excluded={}
    for i,(name,contents) in enumerate(groups.items()):
        if i%32==0:
            check_read("Проверяем подписи Apple · "+str(i)+" из "+str(len(groups))+"…")
        require(0<len(contents)<=4096 and sum(map(len,contents.values()))<=16*MiB,
                "Invalid OTA bundle size")
        require({"Info.plist","carrier.plist","signatures/common.plist"}<=contents.keys(),
                "Incomplete OTA carrier package")
        info=_plist(contents["Info.plist"])
        carrier=_plist(contents["carrier.plist"])
        ident,ver=info.get("CFBundleIdentifier"),info.get("CFBundleVersion")
        require(isinstance(ident,str) and ident.startswith("com.apple.") and isinstance(ver,str)
                and re.fullmatch(r"\d+(?:\.\d+)*",ver),"Invalid OTA package identity")
        # Do not strip resources or change digest groups. An unmodelled file
        # makes this *entire* package unavailable, not every other operator.
        if identity:
            from .origin import witness
            witness(*identity,name,contents)
        elif "CBMessage.loctable" in contents:
            # The caller did not establish a device-bound origin witness.
            excluded[name]="unsupported_resource"
            continue
        try:
            for path in contents:
                signature_group(path)
        except BuildError:
            excluded[name]="unsupported_resource"
            continue
        try:
            signed=verify_apple_signatures(contents)
        except Exception as exc:
            raise SignatureError() from exc
        require(isinstance(signed,dict) and "common" in signed,"No common Apple signature")
        children=sorted({n.split("/")[0] for n in contents})
        overrides=sorted(n for n in contents if n.startswith("overrides_") and n.endswith(".plist") and "/" not in n)
        rows[name]=dict(bundle=name,identifier=ident,version=ver,
            name=str(info.get("CFBundleName") or name.removesuffix(".bundle")),
            public_name=str(carrier.get("CarrierName") or ""),files=children,
            override_groups=[n[10:-6].split("_") for n in overrides],override_files=overrides,
            metadata_verified=True,apple_signatures_verified=True)
    require(rows and len(excluded)<len(rows), "Unsupported OTA carrier layout")
    for name in excluded:
        del groups[name]
    resolved={}
    for name in aliases:
        current=name
        for _ in range(16):
            if current in groups:
                resolved[name]=current
                break
            if current not in aliases:
                break
            current=aliases[current]
    return groups, dict(profiles=rows,excluded=excluded,aliases=aliases,resolved_aliases=resolved,
                        unresolved_aliases={k:v for k,v in aliases.items() if k not in resolved},
                        numeric_aliases={k:v for k,v in resolved.items() if re.fullmatch(r"\d{5,6}",k)})


class OTAImage:
    remote=None
    def __init__(self,metadata,tree):
        self._data=metadata
        self._tree=tree

    def index(self):
        return dict(self._data)

    def extract_bundle(self,bundle,destination):
        check_read()
        require(bundle in self._tree and re.fullmatch(r"[A-Za-z0-9_.+-]+\.bundle",bundle),"Invalid OTA bundle")
        dest=Path(destination)
        require(not dest.exists() and dest.name==bundle,"Invalid OTA destination")
        dest.mkdir(parents=True,mode=0o700)
        for sub,content in self._tree[bundle].items():
            parts=sub.split("/")
            root=dest
            for part in parts[:-1]:
                root=safe_child(root,part)
                root.mkdir(exist_ok=True,mode=0o700)
            with safe_child(root,parts[-1]).open("xb") as handle:
                handle.write(content)
        from .origin import witness
        witness(self._data['device'],self._data['build'],self._data['hardware'],bundle,self._tree[bundle])
        return dest


# This small in-memory snapshot avoids requesting the same ~50 MB a second
# time when a user selects packages. It is not the on-disk bundle cache.
@lru_cache(maxsize=1)
def open_ota(url,device,hardware,build,version):
    from .ipsw import RemoteRange, checked_zip
    require(valid_ota_url(url),"Invalid OTA URL")
    from .os_labels import os_title
    check_read("Проверяем обновление Apple для "+os_title(device,build,version)+"…")
    from .pinned_transport import image_session
    with image_session(),RemoteRange(url) as remote, checked_zip(remote) as archive:
        confirm_target(archive,device,hardware,build,version)
        rows,files=collect(archive,check_read,tablet=device in TABLETS)
        tree,listing=_index(rows,files,identity=(device,build,hardware))
        check_read()
        return OTAImage(dict(format=1,device=device,hardware=board_component(hardware),build=build,ios=version,
            source_url=url,source_type="ota",downloaded_bytes=remote.transferred,
            http_requests=remote.requests,**listing),tree)
