"""Reproducible, read-only rendering index for the offline profile guide.

To refresh, run the diagnostic target 'guidefields' after rebuilding the
desktop from these sources. Then pass its GuideReadings.json to --import.
Only presentation text and indices for the built-in examples are used.
"""
from pathlib import Path
import hashlib
import json
import sys

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "app" / "Assets"
OUT = ROOT / "dev" / "GuideReadings.json"
KINDS = {"File","Board","Conditional","Region","System","Omitted","Masked","Companion"}


def read(path):
    return json.loads(path.read_bytes())


def identity(target):
    return target["product"] + "/" + target["build"]


def source_hash():
    sources = [ASSETS / x for x in ("GuideExamples.json","FieldAtlas.json","GuideMatches.json",
                                      "GuideDetails.json","VoiceExamples.json","Builds.json","SystemEvidence.json","MarketEvidence.json",
                                      "Regions.json","ProfileGuide.json","CarrierNetworks.json","TabletNetworks.json","ServiceRecords.json")]
    sources += [ROOT / "engine" / "lib" / "profile_info.py", ROOT / "qa" / "ExportOfflineReadings.cs"]
    sources += sorted((ASSETS / "Guides").glob("*.json"))
    sources += [ROOT / "app" / "Domain" / (name + ".cs")
                for name in ("AccessProtocols","Catalog","CarrierNetworks","EvsChoices","FieldReading","FieldAtlas","FieldSupport","FieldContext","MarketEvidence","MessageCenter","NetworkNotes","ServiceFacts","ServiceEvidence","SystemEvidence","NetworkGuide","GuideDetails","GuideMatches","Handbook","Protocol")]
    h = hashlib.sha256()
    for path in sources:
        name = path.relative_to(ROOT).as_posix()
        h.update(name.encode("utf-8") + b"\0")
        h.update(hashlib.sha256(path.read_bytes().replace(b"\r\n",b"\n")).digest())
    return h.hexdigest()


def roster(files):
    values = [f["name"] + "@" + f["version"] + ("|1" if f["bundled"] else "|0") for f in files]
    return hashlib.sha256("\n".join(values).encode()).hexdigest()


def linked_examples(base):
    """Reuse only a complete roster. Per-release context comes from the desktop."""
    catalog = {identity(g["target"]):g for g in base}
    menu = read(ASSETS / "Builds.json")
    claimed = set(catalog)
    links = []
    for record in read(ASSETS / "GuideMatches.json"):
        src, target = record["source"], record["target"]
        original = catalog[identity(src)]
        code = target["build"]
        index = identity(target)
        if (src != original["target"] or src["product"] != target["product"]
                or src["hardware"] != target["hardware"] or index in claimed):
            raise ValueError("Invalid guide cross-reference")
        claimed.add(index)
        choices = [item for item in menu[target["product"]] if item["build"] == code]
        if len(choices) != 1 or choices[0]["version"] != target["version"]:
            raise ValueError("Unrecognised linked release")
        row = choices[0]
        label = row["label"]
        ota = label.endswith(" · OTA")
        label = label.removesuffix(" · OTA").strip()
        if row["channel"]=="beta" and label==row["version"]+" beta":
            label += " 1"
        elif label==row["version"]:
            label += {"rc":" RC","beta":" beta"}.get(row["channel"],"")
        system = "iPadOS" if src["product"].startswith("iPad") else "iOS"
        model, sep, _ = original["title"].rpartition(" · "+system+" ")
        title = model+sep+label+" ("+code+")"+(" · OTA" if ota else "")
        rows = [f for f in original["files"] if not f["bundled"]]
        if not model or not sep or len(rows)!=record["count"] or roster(rows)!=record["roster"]:
            raise ValueError("Unconfirmed reference")
        links.append(dict(title=title,target=target,files=rows,equivalent=identity(src)))
    return links


def unpack(payload):
    """Expand only validated vectors and whole lines from the diagnostic export.

    A shared reference identifies exactly the same ordered set of 31 fields.
    The roster, release and source of every row are checked separately in main.
    """
    if type(payload) is not dict or type(payload.get("schema")) is not int or payload["schema"]!=2:
        raise ValueError("Unexpected reading index format")
    paragraphs=payload["paragraphs"]
    vectors=payload["vectors"]
    pool=payload["pool"]
    maps=payload["maps"]
    if (type(vectors) is not list or not 1<=len(vectors)<=50000
            or type(paragraphs) is not list or not 1<=len(paragraphs)<=100000
            or type(pool) is not list or not 1<=len(pool)<=100000
            or type(maps) is not dict or not 1<=len(maps)<=512):
        raise ValueError("Unexpected dictionary shape")
    if (not all(type(t) is str and len(t)<4000 and "\n" not in t and "\r" not in t for t in paragraphs)
            or len(set(paragraphs))!=len(paragraphs)):
        raise ValueError("Malformed note dictionary")
    if (not all(type(row) is list and len(row)==31 and
            all(type(n) is int and 0<=n<len(pool) for n in row) for row in vectors)
            or len(set(map(tuple,vectors)))!=len(vectors)):
        raise ValueError("Malformed reading vector")
    used=set()
    rows=[]
    for row in pool:
        if (type(row) is not list or len(row)!=6 or type(row[4]) is not list or not 1<=len(row[4])<=32
                or not all(type(n) is int and 0<=n<len(paragraphs) for n in row[4])
                or sum(len(paragraphs[n])+1 for n in row[4])>4000):
            raise ValueError("Malformed note reference")
        used.update(row[4])
        rows.append(row[:4]+["\n".join(paragraphs[n] for n in row[4]),row[5]])
    if len(used)!=len(paragraphs):
        raise ValueError("Orphan note")
    # Each quick view is bound to the exact file vector. A service seen in a
    # paragraph of generic help must not turn into a setting of this file.
    related=payload["related"]
    if type(related) is not dict:
        raise ValueError("Invalid secondary settings")
    for key,text in related.items():
        if (type(key) is not str or not key.isascii() or not key.isdecimal() or len(key)>6
                or str(int(key))!=key or int(key)>=len(rows) or type(text) is not str
                or not text.strip() or len(text)>800 or "\n" in text or "\r" in text):
            raise ValueError("Unexpected secondary setting")
        cell=rows[int(key)]
        if (cell[2]!="Omitted" or not cell[5] or cell[5]==text
                or "Связанная настройка · "+text not in cell[4]):
            raise ValueError("Wrong linked setting")
    briefs=payload["briefs"]
    shortcuts=payload["shortcuts"]
    if (type(briefs) is not list or type(shortcuts) is not list or not 1<=len(briefs)<=len(pool)
            or len(shortcuts)!=len(vectors)):
        raise ValueError("Invalid topic dictionary")
    captions={14:("APN",),30:("eSIM","Перенос SIM"),12:("RCS",),15:("Bluetooth",),0:("Начало звонка",)}
    for item in briefs:
        if (type(item) is not list or len(item)!=6 or type(item[0]) is not int
                or item[1] not in captions.get(item[0],()) or not item[2]
                or not all(type(s) is str and len(s)<1700 and "Нет данных" not in s and "\x00" not in s for s in item[1:])
                or not (item[3] or item[4]) or bool(item[4])!=bool(item[5])):
            raise ValueError("Invalid topic")
    if len(set(map(tuple,briefs)))!=len(briefs):
        raise ValueError("Duplicate topic")
    def short(k):
        val,source,kind=rows[k][:3]
        if kind in ("Unavailable","Masked"):
            raise ValueError("Restricted quick value")
        return (source+" · " if kind in ("Conditional","Companion","Region","System") else "")+val
    linked=set()
    for vector,items in zip(vectors,shortcuts,strict=True):
        if (type(items) is not list or not 1<=len(items)<=len(captions)
                or not all(type(n) is int and n in range(len(briefs)) for n in items)):
            raise ValueError("Invalid topic links")
        slots=[briefs[n][0] for n in items]
        if len(set(slots))!=len(slots) or 14 not in slots:
            raise ValueError("Missing or repeated topic")
        linked.update(items)
        for n in items:
            field,_,_,local,explanation,source=briefs[n]
            detail=rows[vector[field]][4]
            if field==14:
                if local!="Интернет · "+short(vector[14])+"\nРаздача · "+short(vector[15]):
                    raise ValueError("Wrong APN roles")
                if explanation not in detail and explanation not in rows[vector[15]][4]:
                    raise ValueError("Unrelated APN statement")
            elif local not in detail or explanation not in detail or (source and field!=30):
                raise ValueError("Unrelated topic")
    if len(linked)!=len(briefs):
        raise ValueError("Orphan topic")
    decoded={}
    used=set()
    for key,group in maps.items():
        ids=group["indices"]
        if (type(ids) is not list or not 1<=len(ids)<=8192
                or not all(type(n) is int and 0<=n<len(vectors) for n in ids)):
            raise ValueError("Invalid row index")
        used.update(ids)
        decoded[key]=dict(group,indices=[vectors[n] for n in ids])
    if len(used)!=len(vectors):
        raise ValueError("Orphan vector")
    return dict(payload,maps=decoded,pool=rows)


def main(path=OUT, update=False, packed=False):
    if path.stat().st_size>=12*1024*1024:
        raise ValueError("Oversized compact guide")
    raw=read(path)
    data=unpack(raw)
    original = read(ASSETS / "GuideExamples.json")
    fields = original["fields"]
    sets = original["snapshots"] + [read(f) for f in sorted((ASSETS / "Guides").glob("*.json"))]
    sets.extend(linked_examples(sets))
    fingerprint = source_hash()
    if not update and fingerprint != data.get("source"):
        raise ValueError("Desktop projection changed. Regenerate the guidefields snapshot.")
    if not (data["schema"] == 2 and fields == data["fields"] and len(fields) == 31
            and set(data['tablet']) == {30,7,8,9,10,20,22,14,15} and len(data['tablet']) == 9
            and len(sets) == len(data["maps"]) == len(set(identity(s["target"]) for s in sets))):
        raise ValueError("Wrong firmware or field schema")
    pool = data["pool"]
    for row in pool:
        if not (isinstance(row,list) and len(row) == 6 and all(type(v) is str and len(v) < 4000 for v in row)
                and all(v.strip() for v in row[:5]) and row[2] in KINDS
                and all("Нет данных" not in v and "\x00" not in v for v in row)):
            raise ValueError("Incomplete or unexpected reading")
    manual=read(ASSETS / "ProfileGuide.json")
    named={(r["platform"],r["name"],i):r for r in manual["fieldLinks"] if r["name"] for i in r["fields"]}
    visible=raw["maps"]
    visited = set()
    for s in sets:
        group = data["maps"][identity(s["target"])]
        if group.get("equivalent") != s.get("equivalent",""):
            raise ValueError("Wrong linked release")
        files = s["files"]
        if group["Title"] != s["title"] or group["roster"] != roster(files) or len(files) != len(group["indices"]):
            raise ValueError("Example no longer matches profile order and version")
        platform="iPad" if s["target"]["product"].startswith("iPad") else "iPhone"
        for f,position in zip(files,visible[identity(s['target'])]['indices'],strict=True):
            for n in data['shortcuts'][position]:
                field,_,_,_,note,source=data['briefs'][n]
                if platform=="iPad" and field not in data["tablet"]:
                    raise ValueError("Phone topic in an iPad catalogue")
                if not source:
                    continue
                rule=named.get((platform,f["name"],field))
                if not rule and field==14:
                    rule=named.get((platform,f["name"],15))
                if (f["bundled"] or not rule or f.get("international") and not rule.get("travel")
                        or source not in manual["sources"] or rule["source"]!=source or rule["fact"]!=note):
                    raise ValueError("Mismatched network advice")
        for f,vector in zip(files,group["indices"],strict=True):
            if len(f["values"]) != len(vector) or len(vector) != 31:
                raise ValueError("Wrong column count")
            for literal,idx in zip(f["values"],vector,strict=True):
                if type(idx) is not int or not 0 <= idx < len(pool):
                    raise ValueError("Wrong reading index")
                entry=pool[idx]
                visited.add(idx)
                if entry[2] in ("File","Board") and entry[0]!=literal:
                    raise ValueError("A direct fact must equal the original")
                if entry[2]=="Masked" and entry[0]!=literal:
                    raise ValueError("Do not expose a redacted field")
    if len(visited)!=len(pool):
        raise ValueError("Orphan readings")
    if update:
        if path.resolve()==OUT.resolve():
            raise ValueError("Use the unmodified diagnostic export")
        raw["source"]=fingerprint
        content=(json.dumps(raw,ensure_ascii=False,sort_keys=True,separators=(",",":"))+"\n").encode("utf-8")
        if len(content)>=12*1024*1024:
            raise ValueError("Oversized final guide")
        OUT.write_bytes(content)
    return (raw if packed else data), sets


if __name__=="__main__":
    if len(sys.argv)==3 and sys.argv[1]=="--import":
        original=Path(sys.argv[2])
        main(original,True)
    elif len(sys.argv)!=1:
        raise SystemExit("guide_readings.py [--import path-to-GuideReadings.json]")
    preview, catalogues=main()
    print("OK",len(catalogues),"catalogues,",sum(len(c["files"]) for c in catalogues),"profiles,",len(preview["pool"]),"types")
