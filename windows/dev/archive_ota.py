"""Read the display context from official full OTA archives. No extraction to disk."""
import io
import plistlib
import re
from field_atlas import ASSETS, read, roster, snapshot, firmware_download, denied_for
from carrier_semantics import _merge, _board_sources
from carrier_cdn import ota_archive as oa
from carrier_cdn.ota import confirm_target
from carrier_cdn.ipsw import RemoteRange, checked_zip
from carrier_cdn.pinned_transport import image_session
from carrier_cdn.discovery import valid_ota_url
from carrier_cdn.download_retry import check_read
from carrier_cdn.catalog_facts import encode_layer
from archive_ipsw import flags, presence

if not __debug__:
    raise RuntimeError("Run with verification enabled")


def pull(stream, requests, found, country):
    source = oa._Payload(oa._pbzx(stream))
    for i in range(250000):
        if i%128==0:
            check_read(network=True)
        record = oa._entry(source)
        if not record:
            break
        path,kind,size,_ = record
        if path.startswith(b'System/Library/') and path>country+b'\xff':
            break
        if path not in requests:
            source.take(size)
            continue
        length,crc = requests[path]
        assert kind==70 and size==length and path not in found
        data = source.take(size)
        assert len(data)==length and oa.cksum(data)==crc
        found[path]=data
        if found.keys()==requests.keys():
            break


def policies(z, device, board):
    raw = oa.member(z,"AssetData/post.bom",64*oa.MiB)
    links = oa.member(z,"AssetData/payloadv2/links.txt",16*oa.MiB)
    native = oa.PAD_BASE if device.startswith("iPad") else oa.BASE
    country = native.replace(b"Carrier Bundles/",b"CountryBundles/")
    settings = read(ASSETS/"SystemEvidence.json")
    folders = {}
    wanted = {}
    for root in (native,country):
        view = oa.bom_carriers(raw,root,context={"Default.bundle"} if root==native else None)
        groups = sorted({name.split("/",1)[0] for name in view if "/" in name})
        assert 0<len(groups)<2048
        for group in groups:
            assert group not in folders and group.endswith(".bundle")
            files = {path.split("/",1)[1]:pair for path,pair in view.items()
                     if path.startswith(group+"/") and isinstance(pair,tuple)}
            names = ["carrier.plist",*_board_sources(files,board)[1]]
            assert 0<len(names)<=16
            targets=[]
            for name in names:
                path = root+(group+"/"+name).encode("ascii")
                assert path not in wanted and 0<files[name][0]<=1<<20
                wanted[path]=files[name]
                targets.append(path)
            folders[group]=targets
    assert {"Default.bundle","Russia.bundle","Belarus.bundle"}<=folders.keys()
    assert sum(length for length,_ in wanted.values())<=24*oa.MiB
    aliases={}
    current=None
    for line in links.splitlines():
        if line.startswith(b"="):
            current=line[1:]
        elif line.startswith(b"+") and line[1:] in wanted:
            path=line[1:]
            assert current in wanted and current!=path and path not in aliases and wanted[path]==wanted[current]
            aliases[path]=current
    assert not set(aliases).intersection(aliases.values())
    requests={k:v for k,v in wanted.items() if k not in aliases}
    parts=sorted(f.filename for f in z.infolist() if re.fullmatch(r"AssetData/payloadv2/payload\.[0-9]{3}",f.filename))
    assert 3<=len(parts)<=128
    found={}
    order=[parts[0],parts[-1],parts[-2]]
    if z.getinfo(parts[0]).file_size<oa.MiB and z.getinfo(parts[1]).file_size<=32*oa.MiB:
        order=[parts[0],parts[1],parts[-3],parts[-1],parts[-2]]
    for part in dict.fromkeys(order):
        if requests.keys()==found.keys():
            break
        entry=oa._zipitem(z,part,512*oa.MiB)
        with z.open(entry) as source, io.BufferedReader(source,buffer_size=2*oa.MiB) as stream:
            pull(stream,requests,found,country)
    assert requests.keys()==found.keys(), (len(requests),len(found))
    rows={}
    for name,targets in folders.items():
        config={}
        for path in targets:
            chunk=found[aliases.get(path,path)]
            part=plistlib.loads(chunk)
            assert type(part) is dict
            config=_merge(config,part)
        present,ims=presence(config)
        policy=encode_layer(config)
        assert all(p=="-" or present[i]=="+" for i,p in enumerate(policy))
        rows[name]=dict(present=present,ims=ims,policy=policy,
            extra=flags(config,settings["keys"] if name=="Default.bundle" else settings["additional"]))
    return rows


def inspect(key):
    url,device,board,code,version=dict(roster())[key]
    assert valid_ota_url(url) and snapshot.catalog(device,code,board) and not denied_for(key)
    with firmware_download(lambda:False,lambda msg:None),image_session(),RemoteRange(url) as remote,checked_zip(remote) as z:
        confirm_target(z,device,board,code,version)
        layers=policies(z,device,board)
        policy="|".join(layers[k]["policy"] for k in ("Default.bundle","Russia.bundle","Belarus.bundle"))
        return dict(key=key,policy=policy,layers=layers,size=remote.transferred,requests=remote.requests)
