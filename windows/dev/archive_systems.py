"""Reproduce the separate OS and regional context for the profile library.

Run --fetch KEY --folder DIR for one Apple source and --combine --folder DIR
--output NEW_FILE to verify all observations against the distributed table.
These are read-only facts from the matching OS, not installation policies.
"""
import argparse
import json
from pathlib import Path
import re

from field_atlas import ASSETS, read, roster, snapshot, denied_for
from carrier_cdn.discovery import valid_ota_url
from carrier_cdn.snapshot_id import SHA256

if not __debug__:
    raise RuntimeError("Run with verification enabled")


def summarise(key, item, markets):
    layers = item["layers"]
    assert item["key"]==key and denied_for(key).isdisjoint(layers)
    assert set(layers)=={"Default.bundle", *(name+".bundle" for name in markets)}
    native = ("Default.bundle","Russia.bundle","Belarus.bundle")
    policy = "|".join(layers[k]["policy"] for k in native)
    assert item["policy"]==policy
    declared = set()
    areas = {}
    for name,row in sorted(layers.items()):
        default = name=="Default.bundle"
        present,values,extra = row["present"],row["policy"],row["extra"]
        assert re.fullmatch(r"[+-]{31}",present)
        assert re.fullmatch(r"[-01wicl4]{31}",values)
        assert re.fullmatch(r"[.+-]{8}" if default else r"[.+-]{2}",extra)
        assert type(row["ims"]) is bool
        for i,flag in enumerate(values):
            assert (flag!="-")==(present[i]=="+"), (key,name,i)
            if flag=="-":
                continue
            if default:
                assert flag in ("wic" if i in (3,4) else "l4" if i==22 else "01")
            else:
                assert flag in "01" and i in (0,1,2,7,8,9)
                declared.add(i)
        if not default and (values.strip("-") or extra.strip(".")):
            areas[name[:-7]] = [values,extra]
    base = layers["Default.bundle"]
    survey = dict(general=base["present"],count=len(markets),imsApn=base["ims"],
                  countries="".join("+" if i in declared else "-" for i in range(31)))
    return dict(policy=policy, details=base["extra"], survey=survey, areas=areas)


def generate(sources, records):
    markets={item["key"] for item in read(ASSETS/"MarketEvidence.json")["items"]}
    assert len(markets)==225 and sources.keys()==records.keys()
    groups,lookup,ids = [],{},{}
    for key,(_,product,board,code,version) in sorted(sources.items()):
        catalog = snapshot.catalog(product,code,board)
        assert catalog and denied_for(key).isdisjoint(catalog) and key==product+"_"+board+"_"+code
        entry=summarise(key,read(records[key]),markets)
        label=json.dumps(entry,sort_keys=True)
        if label not in ids:
            ids[label]=len(groups)
            groups.append(entry)
        index="|".join((product,board.upper()+"AP",code,version))
        assert index not in lookup
        lookup[index]=ids[label]
    return dict(schema=1,source=SHA256,groups=groups,targets=lookup)


def encode(data):
    return (json.dumps(data,sort_keys=True,ensure_ascii=False,separators=(",",":"))+"\n").encode()


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    task=parser.add_mutually_exclusive_group(required=True)
    task.add_argument("--fetch")
    task.add_argument("--combine",action="store_true")
    parser.add_argument("--folder",type=Path,required=True)
    parser.add_argument("--output",type=Path)
    args=parser.parse_args()
    sources=dict(roster())
    if args.fetch:
        if args.fetch not in sources:
            parser.error("Choose an exact target from the archive")
        url=sources[args.fetch][0]
        if valid_ota_url(url):
            from archive_ota import inspect
        else:
            from archive_ipsw import inspect
        path=args.folder/(args.fetch+".json")
        if path.exists():
            parser.error("Use a new path")
        args.folder.mkdir(parents=True,exist_ok=True)
        result=inspect(args.fetch)
        with path.open("xb") as file:
            file.write(encode(result))
        return
    if not args.output or args.output.exists():
        parser.error("--output must refer to a new file")
    output=encode(generate(sources,{key:args.folder/(key+".json") for key in sources}))
    if output.replace(b"\r\n",b"\n")!=(ASSETS/"ArchiveSystems.json").read_bytes().replace(b"\r\n",b"\n"):
        raise ValueError("Measured settings disagree with the archived records")
    with args.output.open("xb") as file:
        file.write(output)
    print("Verified",len(sources),"builds and",len(sources)*225,"regional files")


if __name__=="__main__":
    main()
