"""Verify references for the original sets supplied with the application.

The ordinary check needs only the public build input profiles.zip and the
committed comparison list. With --apple PRODUCT BUILD, repeat a named
comparison online directly against an Apple restore image. Nothing is
installed or extracted to a directory. No USB device or user data is read.
"""
from pathlib import Path
import argparse
import hashlib
import json
import re
import tempfile
import zipfile

from field_atlas import (
    ASSETS, checks, firmware_download, origin, profile_details, read,
    reference, roster, snapshot, _verify_identity,
)
from carrier_cdn.discovery import Discovery
from carrier_cdn.tablets import PHONE_BOARDS
from profile_info import describe

if not __debug__:
    raise RuntimeError("Run with verification enabled")


def public_view(raw, product, board):
    values, facts = profile_details(raw,board,product)
    labels = [v for _,v in describe(values)]
    lines = [facts["fieldBasis"],*labels]
    assert len(labels)==31 and not any("\n" in line or "\r" in line for line in lines)
    return hashlib.sha256("\n".join(lines).encode()).hexdigest()


def inventory(path):
    with zipfile.ZipFile(path) as archive:
        catalog = json.loads(archive.read("catalog.json"))
        for family in catalog["families"]:
            for record in [*family["donors"],catalog["revert"]]:
                prefix = record["path"]+"/"
                name,version = record["label"].rsplit(" ",1)
                raw = {n[len(prefix):]:archive.read(n) for n in archive.namelist()
                       if n.startswith(prefix) and not n.endswith("/")}
                _verify_identity(raw,dict(identifier=record["identifier"],version=version))
                if not checks.verify_apple_signatures(raw):
                    raise ValueError("Invalid source package")
                digest = reference.fingerprint(raw).hex()
                for product in family["products"]:
                    hardware = PHONE_BOARDS[product]
                    board = hardware.lower().removesuffix("ap")
                    yield (product,name,version),(hardware,digest,public_view(raw,product,board))


def verify(archive,records,complete=True):
    stock = dict(inventory(archive))
    builds = read(ASSETS/"Builds.json")
    public = dict(roster())
    referenced = set()
    for row in records:
        key = product,name,version = (row["product"],row["name"],row["version"])
        assert key not in referenced and key in stock
        referenced.add(key)
        hw,seal,view = stock[key]
        assert (hw,seal,view)==(row["hardware"],row["content"],row["view"])
        board = hw.lower().removesuffix("ap")
        code = row["build"]
        entry, = [b for b in builds[product] if b["build"]==code]
        assert entry["version"]==entry["label"]==row["os"]
        assert row["release"]=="iOS "+entry["version"]+" ("+code+")"
        assert re.fullmatch(r"[a-zA-Z0-9_]{2,64}",name)
        if "_".join((product,board,code)) in public:
            catalog = snapshot.catalog(product,code,board)
            assert catalog[name+".bundle"].hex()==seal
    if complete:
        # A match for one model never implies a match on the other boards.
        assert {k for k in stock if k[1]!="MTS_ru"}<=referenced
        assert {v[1] for v in stock.values()}=={r["content"] for r in records}
    return len(referenced),len({r["content"] for r in records})


def repeat(rows, product, build):
    records = [r for r in rows if r["product"]==product and r["build"]==build]
    assert records
    os_version, = {r["os"] for r in records}
    hw = PHONE_BOARDS[product]
    board = hw.lower().removesuffix("ap")
    verified = [x for x in dict(roster()).values() if x[1:]==(product,board,build,os_version)]
    with tempfile.TemporaryDirectory() as folder,firmware_download(lambda:False,lambda msg:None):
        if verified:
            url = verified[0][0]
        else:
            index = Discovery(Path(folder)/"os")
            url, = [u for r in Discovery.records(index.load(),product)
                    if r["build"]==build and r["version"]==os_version
                    for u in r["urls"] if reference._official(u,product,build,os_version)]
        with origin.apple_image(url,product,hw,build,os_version,repeat=True) as (image,reader):
            index = image.index()
            assert (index["device"],index["hardware"],index["build"],index["ios"],index["source_url"])==(
                product,board,build,os_version,url)
            for record in records:
                name = record["name"]+".bundle"
                raw = image.reference_files(name) if reader is not None else image._tree[name]
                _verify_identity(raw,index["profiles"][name])
                seal = reference.fingerprint(raw)
                if (seal.hex()!=record["content"] or origin.witness(product,build,board,name,raw)!=seal
                        or not checks.verify_apple_signatures(raw)):
                    raise ValueError("Source comparison failed")
                assert public_view(raw,product,board)==record["view"]
    return len(records)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive",type=Path)
    parser.add_argument("--apple",nargs=2,metavar=("PRODUCT","BUILD"))
    args = parser.parse_args()
    records = read(ASSETS/"KitOrigins.json")
    print("Verified local package references",verify(args.archive,records))
    if args.apple:
        print("Verified original:",repeat(records,*args.apple))


if __name__=="__main__":
    main()
