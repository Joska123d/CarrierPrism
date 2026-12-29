"""Reproduce the supplemental service facts from approved Apple releases.

With --online, the public build input profiles.zip and a NEW file path, read
the 19 original catalogues. The 22 verified comparisons reuse their exact
source packages. Only a fixed vocabulary of types and counts can leave this
module. Never send requests to carrier services, store server addresses,
credentials, tokens or user identifiers, or use these facts for installation.
"""
import argparse
import hashlib
from collections import defaultdict
from pathlib import Path
from urllib.parse import urlsplit
import zipfile

from field_atlas import (
    ASSETS, basis, checks, denied_for, firmware_download, origin, read,
    reference, roster, save, snapshot, targets, _verify_identity,
)
from carrier_semantics import board_parameters
from profile_info import HIDDEN_SERVER, NO_SERVER, service_host

if not __debug__:
    raise RuntimeError("Run with verification enabled")


def public_facts(settings):
    # Even for a hidden URL, the independent protocol and schedule entries
    # are public facts. The only output derived from a URL is a protocol check.
    if "CarrierEntitlements" not in settings:
        return None
    data = settings["CarrierEntitlements"]
    assert isinstance(data, dict)
    address = data.get("ServerAddress")
    if not isinstance(address, str) or urlsplit(address).scheme != "https":
        raise ValueError("Unrecognised transport, inspect before rebuilding")
    protocol = data.get("ProtocolVersion")
    assert protocol in (None, "2")

    def interval(name):
        if name not in data:
            return 0
        value = data[name]
        assert type(value) is int and 0 < value <= 9999
        return value

    def flag(name):
        if name not in data:
            return 0
        assert type(data[name]) is bool
        return 1 if data[name] else -1

    def count(name):
        values = data.get(name, [])
        assert isinstance(values, (dict,list)) and len(values) <= 99
        return len(values)

    return dict(protocol=2 if protocol else 0, update=interval("UpdatePeriod"),
                recheck=interval("ProvisioningRecheckPeriod"), extra=count("ExtraEndPoints"),
                transfer=flag("SupportCrossPlatformSIMTransfer"),
                preflight=flag("SupportPreflightOnSource"), actions=count("SupportedActions"))


def record(rows, key, file, files):
    device, board, code = key.split("_")
    basis_text = basis(files,board,device,file)
    settings = board_parameters(files,board)
    facts = public_facts(settings)
    host = service_host(settings)
    assert host == file["values"][30]
    if facts is None:
        assert host == NO_SERVER
        return
    assert host == HIDDEN_SERVER or "." in host
    parts = [device, board.upper()+"AP", code, file["name"], file["version"],
             "1" if file["bundled"] else "0", basis_text, *file["values"]]
    assert len(parts)==38 and not any("\n" in x or "\r" in x for x in parts)
    seal=hashlib.sha256("\n".join(parts).encode()).hexdigest()
    assert seal not in rows
    rows[seal]=facts


def add_kit(rows, sources, archive):
    with zipfile.ZipFile(archive) as z:
        catalog=read_catalog(z)
        for key, sample in sources.items():
            package=[f for f in sample["files"] if f["bundled"]]
            if not package:
                continue
            product=sample["target"]["product"]
            family, = [f for f in catalog["families"] if product in f["products"]]
            for file in package:
                spec, = [r for r in [*family["donors"],catalog["revert"]]
                         if r["label"]==file["name"]+" "+file["version"]]
                prefix=spec["path"]+"/"
                members={n[len(prefix):]: z.read(n) for n in z.namelist()
                         if n.startswith(prefix) and not n.endswith("/")}
                _verify_identity(members,dict(identifier=spec["identifier"],version=file["version"]))
                if not checks.verify_apple_signatures(members):
                    raise ValueError("Invalid source package")
                record(rows,key,file,members)


def read_catalog(z):
    import json
    return json.loads(z.read("catalog.json"))


def collect(rows, key, files, known):
    url, device, board, code, version = known[key]
    expected = snapshot.catalog(device,code,board)
    if not expected or denied_for(key):
        raise ValueError("Not a complete catalogue")
    required={f["name"]+".bundle":f for f in files if not f["bundled"]}
    assert required.keys()==expected.keys()
    with firmware_download(lambda:False,lambda msg:None), \
         origin.apple_image(url,device,board.upper()+"AP",code,version,repeat=True) as (image,reader):
        data=image.index()
        if (data["device"],data["hardware"],data["build"],data["ios"],data["source_url"])!=(
                device,board,code,version,url) or data["profiles"].keys()!=expected.keys():
            raise ValueError("Wrong firmware")
        for name, file in required.items():
            members=image.reference_files(name) if reader is not None else image._tree[name]
            _verify_identity(members,data["profiles"][name])
            seal=reference.fingerprint(members)
            if (seal!=expected[name] or origin.witness(device,code,board,name,members)!=seal
                    or not checks.verify_apple_signatures(members)):
                raise ValueError("Source comparison failed")
            record(rows,key,file,members)


def combine(rows):
    groups=defaultdict(list)
    for seal,facts in sorted(rows.items()):
        groups[tuple(sorted(facts.items()))].append(seal)
    return dict(schema=1, groups=[dict(**dict(fields), seals=seals)
                                  for fields,seals in sorted(groups.items())])


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--online",action="store_true",required=True)
    parser.add_argument("archive",type=Path)
    parser.add_argument("output",type=Path)
    args=parser.parse_args()
    if args.output.exists():
        raise FileExistsError(args.output)
    sources=targets()[0]
    rows={}
    known=dict(roster())
    add_kit(rows,sources,args.archive)
    for key,sample in sources.items():
        collect(rows,key,sample["files"],known)
        print(key,len(rows),flush=True)
    save(args.output,combine(rows))


if __name__=="__main__":
    main()
