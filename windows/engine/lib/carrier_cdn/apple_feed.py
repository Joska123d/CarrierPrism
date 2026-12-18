"""Apple's public restore catalog. No model or personal parameters in the request."""
import plistlib
import re
from .tablets import supported_product
import ssl
import urllib.request
from urllib.error import URLError, HTTPError
from http.client import HTTPException
from datetime import datetime,timezone,timedelta
from .errors import DynamicError, IntegrityError, NetworkError
from .http import _bounded_response, _NoRedirect, USER_AGENT
from .download_retry import check_read
from .util import atomic_write_json,read_json,require

CATALOG="https://itunes.apple.com/check/version"
RESOLVED="https://itunes.apple.com/WebObjects/MZStore.woa/wa/com.apple.jingle.appserver.client.MZITunesClientCheck/version"
LIMIT=16<<20


def _fetch():
    # Allow exactly one documented same-host route. Never follow a
    # redirect to another origin or accept a custom feed.
    op=urllib.request.build_opener(_NoRedirect(),
        urllib.request.HTTPSHandler(context=ssl.create_default_context()))
    headers={"User-Agent":USER_AGENT,"Accept":"application/xml, */*",
             "Accept-Encoding":"identity","Cache-Control":"no-cache"}
    try:
        # Use the resolved endpoint directly to avoid an extra redirect.
        with op.open(urllib.request.Request(RESOLVED,headers=headers),timeout=14) as response:
            require(response.status==200,"Apple catalog response")
            data=_bounded_response(response,LIMIT,"Apple catalog")
    except (OSError,URLError,HTTPError,HTTPException) as exc:
        if isinstance(exc,HTTPError):exc.close()
        raise NetworkError("Apple restore catalog is unavailable") from exc
    check_read()
    return parse(data)


def valid(row,device):
    from .discovery import valid_ipsw_url
    if not isinstance(row,dict) or not supported_product(device):
        return False
    version,build,url=(row.get(k,"") for k in ("version","build","url"))
    if not all(isinstance(s,str) and 0<len(s)<460 for s in (version,build,url)):
        return False
    return bool(re.fullmatch(r"(?:1[89]|[2-9][0-9]|[1-9][0-9]{2})(?:\.[0-9]{1,3}){1,3}",version)
                and re.fullmatch(r"\d{2,3}[A-Z]\d{1,5}[a-z]?",build)
                and url.endswith("_"+version+"_"+build+"_Restore.ipsw")
                and valid_ipsw_url(url,device,build))


def parse(data):
    require(len(data)<=LIMIT,"Apple catalog too large")
    obj=plistlib.loads(data)
    levels=obj.get("MobileDeviceSoftwareVersionsByVersion") if isinstance(obj,dict) else None
    require(isinstance(levels,dict) and len(levels)<=200,"Bad Apple restore catalog")
    results={}
    for number,record in sorted(levels.items(), key=lambda item:int(item[0]) if item[0].isdecimal() else -1):
        versions=record.get("MobileDeviceSoftwareVersions") if isinstance(record,dict) else None
        if not isinstance(versions,dict):
            continue
        for model,entries in versions.items():
            if not isinstance(entries,dict) or not supported_product(model):
                continue
            # Only the public restore endpoint, not OTA deltas, test builds,
            # signing policies or carrier overrides listed elsewhere in the plist.
            universal=entries.get("Unknown",{})
            item=universal.get("Universal",{}) if isinstance(universal,dict) else {}
            restore=item.get("Restore") if isinstance(item,dict) else None
            if not isinstance(restore,dict):continue
            row=dict(version=restore.get("ProductVersion"),build=restore.get("BuildVersion"),
                     url=restore.get("FirmwareURL"))
            if valid(row,model):results[model]=row
    require(0<len(results)<500,"Missing public firmware list")
    return results


def cached(discovery):
    path=discovery.index_path.with_name("apple-releases.json")
    try:
        data=read_json(path,max_bytes=1<<20)
        if data.get("source")!=CATALOG:return {},None
        when=datetime.fromisoformat(data["checked"])
        if not when.tzinfo or when>datetime.now(timezone.utc):return {},None
        return {k:v for k,v in data["models"].items() if valid(v,k)},when
    except (OSError,ValueError,TypeError,KeyError,AttributeError):return {},None


def lookup(discovery, *, force=False, offline=False):
    """Return records, check time, state. Disk fallback is never an online success."""
    rows,when=cached(discovery)
    if offline:return rows,when,"offline"
    if not force and rows and when and datetime.now(timezone.utc)-when<timedelta(hours=1):
        return rows,when,"recent"
    check_read("Проверяем список выпусков Apple…")
    try:
        rows=_fetch()
    except (NetworkError,IntegrityError,plistlib.InvalidFileException,ValueError,OSError) as exc:
        from .download_retry import ReadStopped
        if isinstance(exc,ReadStopped):raise
        return rows,when,"offline"
    when=datetime.now(timezone.utc)
    atomic_write_json(discovery.index_path.with_name("apple-releases.json"),
                      dict(source=CATALOG,checked=when.isoformat(),models=rows))
    return rows,when,"live"


def record(row,device):
    if not valid(row,device):return None
    return dict(device=device,version=row["version"],build=row["build"],released="",
                channel="stable",urls=[row["url"]],official=True)
