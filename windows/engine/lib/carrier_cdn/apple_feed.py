"""Apple's public restore catalog. No model or personal parameters in the request."""
import plistlib
from storage_safety import data_lock
import re
from .tablets import supported_product
import ssl
import urllib.request
from urllib.error import URLError, HTTPError
from http.client import HTTPException
from datetime import datetime,timezone,timedelta
from .errors import IntegrityError, NetworkError
from .http import _bounded_response, _NoRedirect, USER_AGENT, network_disabled, require_network
from .download_retry import check_read
from .util import atomic_write_json,read_json,require,plist_mapping

CATALOG="https://itunes.apple.com/check/version"
RESOLVED="https://itunes.apple.com/WebObjects/MZStore.woa/wa/com.apple.jingle.appserver.client.MZITunesClientCheck/version"
LIMIT=16<<20


def _fetch():
    require_network()
    # Allow exactly one documented same-host route. Never follow a
    # redirect to another origin or accept a custom feed.
    op=urllib.request.build_opener(_NoRedirect(),
        urllib.request.HTTPSHandler(context=ssl.create_default_context()))
    headers={"User-Agent":USER_AGENT,"Accept":"application/xml, */*",
             "Accept-Encoding":"gzip","Cache-Control":"no-cache"}
    try:
        # Use the resolved endpoint directly to avoid an extra redirect.
        with op.open(urllib.request.Request(RESOLVED,headers=headers),timeout=14) as response:
            require(response.status==200,"Apple catalog response")
            data=_bounded_response(response,LIMIT,"Apple catalog",allow_gzip=True)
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
    obj=plist_mapping(data, LIMIT, "Malformed Apple restore catalog")
    levels=obj.get("MobileDeviceSoftwareVersionsByVersion")
    require(isinstance(levels,dict) and len(levels)<=200,"Bad Apple restore catalog")
    results={}
    numeric=(key for key in levels if isinstance(key,str) and re.fullmatch(r"[1-9][0-9]{0,5}",key))
    for number in sorted(numeric,key=int):
        record=levels[number]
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


class _PublicRows(dict):
    """Only the current response is iterable. A missing model has its own age."""
    def __init__(self,now,previous=()):
        super().__init__(now)
        self.previous=dict(previous)


def for_model(rows,model):
    """Return a restore hint and the original time if it was missing in the last response."""
    if model in rows:
        return rows[model],None
    return getattr(rows,'previous',{}).get(model,(None,None))


def _saved(data,rows,checked):
    if not isinstance(data,dict):return {}
    saved={}
    for model,raw in data.items():
        if model in rows or not valid(raw,model):continue
        try:
            when=datetime.fromisoformat(raw.get("checked",""))
            if not when.tzinfo or when>checked:continue
        except (ValueError,TypeError,OverflowError):
            continue
        saved[model]=({k:raw[k] for k in ("version","build","url")},when)
        if len(saved)>=499:break
    return saved


def cached(discovery):
    path=discovery.index_path.with_name("apple-releases.json")
    try:
        data=read_json(path,max_bytes=1<<20)
        if data.get("source")!=CATALOG:return {},None
        when=datetime.fromisoformat(data["checked"])
        if not when.tzinfo or when>datetime.now(timezone.utc):return {},None
        rows={k:v for k,v in data["models"].items() if valid(v,k)}
        if not 0<len(rows)<500:return {},None
        return _PublicRows(rows,_saved(data.get("previous"),rows,when)),when
    except (OSError,ValueError,TypeError,KeyError,AttributeError):return {},None


def lookup(discovery, *, force=False, offline=False):
    """Return records, check time, state. Disk fallback is never an online success."""
    path=discovery.index_path.with_name("apple-releases.json")
    observed=discovery._revision(path)
    rows,when=cached(discovery)
    if offline or network_disabled():return rows,when,"offline"
    if not force and rows and when and datetime.now(timezone.utc)-when<timedelta(hours=1):
        return rows,when,"recent"
    check_read("Проверяем список выпусков Apple…")
    try:
        current=_fetch()
    except (NetworkError,IntegrityError,plistlib.InvalidFileException,ValueError,OSError) as exc:
        from .download_retry import ReadStopped
        if isinstance(exc,ReadStopped):raise
        # A concurrent session may have refreshed or removed the directory
        # while this request was waiting for a connection.
        check_read()
        if discovery._revision(path)!=observed:
            return (*cached(discovery),"offline")
        return rows,when,"offline"
    # A truncated but well-formed response must not erase the only known
    # iPadOS entry when iOS is available (or vice versa). Store at most one
    # hint per missing device separately, never rewriting its timestamp.
    checked=datetime.now(timezone.utc)
    earlier=dict(getattr(rows,"previous",{}))
    if when:earlier.update({k:(v,when) for k,v in rows.items()})
    saved={}
    for key,(row,stamp) in sorted(earlier.items(),key=lambda item:item[1][1],reverse=True):
        if key in current or stamp>checked:continue
        saved[key]={k:row[k] for k in ("version","build","url")}
        saved[key]["checked"]=stamp.isoformat()
        if len(saved)>=499:break
    value=dict(source=CATALOG,checked=checked.isoformat(),models=current)
    if saved:value["previous"]=saved
    # The HTTP round trip never holds this lock. Prefer the already published
    # peer result to a late response and don't claim an on-demand refresh.
    with data_lock(path.parent,"AppleDirectory",timeout_ms=3500) as lock:
        check_read()
        if lock not in ("ok","abandoned") or discovery._revision(path)!=observed:
            return (*cached(discovery),"offline")
        def unchanged():
            check_read()
            if discovery._revision(path)!=observed:
                raise OSError("Apple release list changed")
        try:
            atomic_write_json(path,value,before_replace=unchanged,verify_moved=True)
        except OSError:
            # A removable drive may have become read-only. Keep the public
            # menu useful for this run, without claiming a durable update.
            check_read()
            if discovery._revision(path)!=observed:
                return (*cached(discovery),"offline")
            return _PublicRows(current,_saved(saved,current,checked)),checked,"memory"
    return _PublicRows(current,_saved(saved,current,checked)),checked,"live"


def record(row,device):
    if not valid(row,device):return None
    return dict(device=device,version=row["version"],build=row["build"],released="",
                channel="stable",urls=[row["url"]],official=True)
