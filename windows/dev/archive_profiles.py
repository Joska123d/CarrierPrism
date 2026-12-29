"""Build the read-only, model-specific library from verified carrier packages.

This is developer tooling. The app never executes this code and never reads
evidence from Data. It cannot authorize installation or change any checks.
With no arguments, print the reference campaign. Use --fetch KEY --folder DIR
for each source, then --combine --folder DIR --output NEW_FILE to reproduce it.
The display index contains no firmware bytes, installation records or tokens.
"""
import argparse
from collections import defaultdict
import gzip
import hashlib
import json
from pathlib import Path
import plistlib
import re
import zipfile

from field_atlas import ASSETS, ROOT, denied_for, read, roster, snapshot
from version_evidence import checked, fetch, publishable, visible
from carrier_cdn.snapshot_id import SHA256
from profile_info import _FIELD_KEYS, _ROAM_ALTERNATE, describe, nested, profile_details
from reference_fields import public_details
from service_evidence import public_facts


if not __debug__:
    raise RuntimeError("Run with verification enabled")


class Pool:
    def __init__(self):
        self.items = []
        self.labels = {}

    def add(self, value):
        key = json.dumps(value, ensure_ascii=False, separators=(",", ":"), sort_keys=True)
        if key not in self.labels:
            self.labels[key] = len(self.items)
            self.items.append(value)
        return self.labels[key]


def flag(x):
    if x is None:
        return -1
    assert type(x) is bool
    return int(x)


def clean(name):
    if (not isinstance(name, str) or not name.strip() or len(name)>240 or
            re.search(r"[\x00-\x1f\x7f<>@]|\d{7,}|://", name)):
        raise ValueError("Unexpected value in the public vocabulary")
    return name


def declarations(settings, trace, labels):
    # Not every human-readable hint is an explicit setting. References to a
    # different release are allowed only for a valid literal in that release.
    mask = 0
    alternative = 0
    for i,source in enumerate(trace.split("|")[1]):
        if source not in "pb" or not publishable(labels[i]):
            continue
        path = _FIELD_KEYS[i]
        if i==4 and not nested(settings,*path) and nested(settings,*_ROAM_ALTERNATE) is not None:
            path = _ROAM_ALTERNATE
        item = nested(settings,*path)
        assert item is not None
        if i in (0,1,2,5,7,8,9,10,11,12,13,17,19,20,21,23,24):
            if type(item) is not bool:
                continue
            assert labels[i]==("Включено" if item else "Выключено")
        if i in (3,4):
            assert labels[i]=={"wifi":"Wi-Fi","ims":"IMS","cellular":"Сотовая сеть"}[item.lower()]
        if i in (14,15,25) and not isinstance(item,list):
            continue
        if i==26 or visible(i,labels[i])==labels[i]:
            mask |= 1<<i
            if path==_ROAM_ALTERNATE:
                alternative = 1
    return mask,alternative


def archived_service(settings):
    # Older packages sometimes store numbers as text or vice versa.
    # Preserve the source type for display. Do not change any profile bytes.
    if "CarrierEntitlements" not in settings:
        return None
    original = settings["CarrierEntitlements"]
    assert isinstance(original, dict)
    if "ServerAddress" not in original:
        assert set(original)=={"SupportedAuthorizationTokens", "SupportedEntitlements"}
        assert all(type(v) is int for v in original.values())
        return dict(noAddress=True)
    data = original.copy()
    update_text = isinstance(data.get("UpdatePeriod"), str)
    if update_text:
        assert data["UpdatePeriod"]=="24"
        data["UpdatePeriod"] = 24
    protocol_number = type(data.get("ProtocolVersion")) is int
    if protocol_number:
        assert data["ProtocolVersion"]==2
        data["ProtocolVersion"] = "2"
    facts = public_facts({"CarrierEntitlements": data})
    return dict(**facts, updateText=update_text, protocolNumber=protocol_number)


def project(files, model, board, fields):
    """Parse again for the actual board, even for an identical file set."""
    settings, raw = profile_details(files, board, model)
    trace = raw.pop("fieldBasis")
    assert trace.startswith("1|") and len(trace)<=1200 and len(trace.split("|")[1])==31
    plane = flag(raw.pop("airplaneCalls", None))
    voice = raw.pop("voiceModes", None)
    raw.pop("beelineIncomingRisk", None)
    details = public_details({"deviceEvidence":raw,"voiceModes":voice})
    rows = describe(settings)
    assert [s for s,_ in rows]==fields and len(fields)==len(_FIELD_KEYS)==31
    labels = [clean(x) for _,x in rows]
    service = archived_service(settings)
    international = settings.get("GlobalMVNO")
    info = plistlib.loads(files["Info.plist"])
    revision = str(info["CFBundleVersion"])
    assert re.fullmatch(r"[0-9]{1,5}(?:\.[0-9]{1,5}){0,3}",revision)
    return (revision, flag(international if type(international) is bool else None),
            details["deviceEvidence"], details.get("voiceModes"), plane, trace, labels, *declarations(settings,trace,labels), service)


def coverage(sources, lookups):
    families = defaultdict(list)
    for key,(_,model,board,code,_) in sources.items():
        expected = snapshot.catalog(model,code,board)
        assert expected and not denied_for(key).intersection(expected)
        lookups[key] = expected
        for name,digest in sorted(expected.items()):
            families[name,digest].append(key)
    return families


def specimens(sources, families, inputs):
    """All listed members must pass. Never extract paths from a supplied ZIP."""
    found = set()
    for key,folder in sorted(inputs.items()):
        _,model,board,code,_ = sources[key]
        metadata = read(folder/(key+".json"))
        expected = snapshot.catalog(model,code,board)
        rows = metadata["fileIndex"]
        assert metadata["target"]==key and rows.keys()==expected.keys()
        with zipfile.ZipFile(folder/(key+".zip")) as z:
            members = sorted(i for refs in rows.values() for i in refs.values())
            assert members==list(range(len(members))) and z.namelist()==list(map(str,members))
            assert sum(item.file_size for item in z.infolist())<=512*1024*1024
            for name,digest in sorted(expected.items()):
                raw = {f:z.read(str(i)) for f,i in rows[name].items()}
                checked(raw,model,board,code,name,digest)
                if (name,digest) in found:
                    continue
                found.add((name,digest))
                yield name,digest,raw
    assert found==set(families)


def generate(sources, inputs):
    if not sources or not inputs or not inputs.keys()<=sources.keys():
        raise ValueError("Unknown selection")
    fields = read(ASSETS/"GuideExamples.json")["fields"]
    lookups = {}
    families = coverage(sources, lookups)
    values, traces, variants, devices, voices = (Pool() for _ in range(5))
    names, versions, rows, services = (Pool() for _ in range(4))
    pages = defaultdict(dict)
    samples = 0
    for name,digest,raw in specimens(sources,families,inputs):
        assert name.endswith(".bundle")
        tag = names.add(clean(name[:-7]))
        same = {}
        for key in families[name,digest]:
            _,model,board,code,_ = sources[key]
            if (model,board) not in same:
                rev,world,device,voice,plane,trace,labels,mask,alternative,service = project(raw,model,board,fields)
                # The identity binds the complete package, not just carrier.plist.
                assert lookups[key][name]==digest
                variant = variants.add([world,devices.add(device),voices.add(voice),
                                        plane,traces.add(trace),values.add(labels),mask,alternative,services.add(service)])
                same[model,board] = rows.add([tag,versions.add(rev),variant])
                samples += 1
            assert name not in pages[key]
            pages[key][name] = same[model,board]
    assert set(pages)==set(sources)
    manifests = []
    for key,(_,model,board,code,version) in sorted(sources.items()):
        expected = lookups[key]
        assert pages[key].keys()==expected.keys()
        h = hashlib.sha256()
        for name in sorted(expected):
            h.update(name.encode()+b"\0"+expected[name])
        manifests.append(dict(product=model,hardware=board.upper()+"AP",
                              build=code,version=version,proof=h.hexdigest(),
                              ids=[pages[key][name] for name in sorted(expected)]))
    return dict(schema=3,source=SHA256,fields=fields,inputs=sorted(inputs),
                distinct=len(families),samples=samples,names=names.items,
                versions=versions.items,values=values.items,traces=traces.items,
                devices=devices.items,voices=voices.items,services=services.items,variants=variants.items,
                rows=rows.items,pages=manifests)


def pack(data):
    content = (json.dumps(data,ensure_ascii=False,separators=(",",":"),sort_keys=True)+"\n").encode()
    return gzip.compress(content,compresslevel=9,mtime=0)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    task = parser.add_mutually_exclusive_group()
    task.add_argument("--fetch")
    task.add_argument("--combine",action="store_true")
    parser.add_argument("--folder",type=Path)
    parser.add_argument("--output",type=Path)
    args = parser.parse_args()
    sources = dict(roster())
    bundled = json.loads(gzip.decompress((ASSETS/"ArchiveProfiles.json.gz").read_bytes()))
    keys = bundled["inputs"]
    assert isinstance(keys,list) and keys==sorted(set(keys)) and set(keys)<=sources.keys()
    if not args.fetch and not args.combine:
        print("\n".join(keys))
        return
    if not args.folder:
        parser.error("--folder required")
    if args.fetch:
        if args.fetch not in keys:
            parser.error("not an input to this survey")
        fetch(args.folder,args.fetch,sources[args.fetch])
        return
    if not args.output or args.output.exists():
        parser.error("--output must refer to a new file")
    output = generate(sources,dict.fromkeys(keys,args.folder))
    if output!=bundled:
        raise ValueError("Replayed catalogue differs from the checked-in table")
    with args.output.open("xb") as file:
        file.write(pack(output))
    print("Verified",output["distinct"],"different packages in",len(output["pages"]),"catalogues")


if __name__=="__main__":
    main()
