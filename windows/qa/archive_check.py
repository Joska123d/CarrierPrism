"""Verify the shipped, read-only firmware index without network or USB.

Run python -B qa/archive_check.py. This validates every catalog against its
own carrier digest inventory, every board/build pair, the deduplicated
projection, cross-release evidence, service references and the OS index.
See dev/archive_profiles.py and dev/archive_systems.py for source replay.
"""
from collections import Counter
from pathlib import Path
import gzip
import hashlib
import json
import re
import sys

if not __debug__:
    raise RuntimeError("Run with verification enabled")
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/"dev"))
from field_atlas import ASSETS, denied_for, read, roster, snapshot
from carrier_cdn.snapshot_id import SHA256

TABLET=frozenset((30,7,8,9,10,20,22,14,15))
PHONE=frozenset(range(31))


def vocabulary(book):
    assert book["schema"]==3 and book["source"]==SHA256
    assert book["fields"]==read(ASSETS/"GuideExamples.json")["fields"]
    for field in ("inputs","names","versions","traces","values","voices","devices",
                  "services","rows","variants"):
        items=book[field]
        assert len(items)==len(set(json.dumps(row,sort_keys=True) for row in items))
    assert len(book["fields"])==len(set(book["fields"]))==31
    assert len(book["names"])==733
    assert all(re.fullmatch(r"[0-9]{1,5}(?:\.[0-9]{1,5}){0,3}",x) for x in book["versions"])
    for row in book["values"]:
        assert len(row)==31 and all(isinstance(s,str) and s.strip() and len(s)<=240
            and not re.search(r"[@<>\x00-\x1f\x7f]|\d{7,}|://",s) for s in row)
    for record in book["devices"]:
        assert record["scope"] in ("board","other","common")
        assert record["list"] in ("none","listed","outside","literal-in","literal-out")
        if record["list"].startswith("literal-"):
            assert record["exact"] and not record["conditions"]
    for v in book["variants"]:
        assert len(v)==9 and all(type(n) is int for n in v)
        world,device,voice,plane,trace,value,mask,alternate,service=v
        for num,key in ((device,"devices"),(voice,"voices"),(trace,"traces"),
                        (value,"values"),(service,"services")):
            assert 0<=num<len(book[key])
        assert world in (-1,0,1) and plane in (-1,0,1)
        assert alternate in (0,1) and (not alternate or mask&16)
        assert 0<=mask<2**31
        literal=book["values"][value]
        markers=book["traces"][trace].split("|")[1]
        assert len(markers)==31
        for i in PHONE:
            if mask>>i&1:
                assert markers[i] in "pb" and literal[i].casefold() not in {
                    "", "нет данных","не задано","не задан","неизвестно",
                    "не указано","не указан","адрес скрыт","—"}
        facts=book["services"][service]
        if facts is not None:
            assert isinstance(facts,dict) and not re.search(r"://|@|\d{7,}",json.dumps(facts))
            if facts.get("noAddress"):
                assert not mask>>30&1 and set(facts)=={"noAddress"}
            elif literal[30]=="Адрес скрыт":
                assert not mask>>30&1 and markers[30] in "pb"
            else:
                assert mask>>30&1 and "." in literal[30]
        else:
            assert not mask>>30&1
    for name,version,variant in book["rows"]:
        assert 0<=name<len(book["names"]) and 0<=version<len(book["versions"])
        assert 0<=variant<len(book["variants"])


def verify(book,system):
    vocabulary(book)
    known=dict(roster())
    assert len(book["pages"])==len(system["targets"])==len(known)==751
    assert len(book["inputs"])==288 and set(book["inputs"])<=known.keys()
    assert system["schema"]==1 and system["source"]==book["source"]
    sources=set()
    pages=set()
    combos={}
    families=set()
    all_ids=set()
    scope=set()
    models=set()
    count=Counter()
    for page in book["pages"]:
        product,hardware,build,version=[page[k] for k in ("product","hardware","build","version")]
        board=hardware[:-2].lower()
        assert hardware==board.upper()+"AP"
        ident=product+"_"+board+"_"+build
        assert ident in known and ident not in pages
        assert (product,board,build,version)==tuple(known[ident][1:])
        pages.add(ident)
        models.add((product,board))
        index=system["targets"]["|".join((product,hardware,build,version))]
        assert 0<=index<len(system["groups"])
        scope.add(index)
        tab=product.startswith("iPad")
        declared=TABLET if tab else PHONE
        count["iPad" if tab else "iPhone"]+=1
        catalog=snapshot.catalog(product,build,board)
        assert len(catalog)==len(page["ids"]) and not denied_for(ident).intersection(catalog)
        proof=hashlib.sha256()
        for name,num in zip(sorted(catalog),page["ids"],strict=True):
            digest=catalog[name]
            proof.update(name.encode()+b"\0"+digest)
            assert type(num) is int and 0<=num<len(book["rows"])
            n,ver,variant=book["rows"][num]
            assert name==book["names"][n]+".bundle"
            assert combos.setdefault((product,board,name,digest),num)==num
            families.add((name,digest))
            if ident in book["inputs"]:
                sources.add((name,digest))
            all_ids.add(num)
            flags=book["variants"][variant]
            if book["values"][flags[5]][30]=="Адрес скрыт":
                assert not tab and not flags[6]>>30&1 and book["services"][flags[-1]]
                assert name in ("Inland_LTE_US.bundle","CarolinaWest_LTE_US.bundle")
                count[name]+=1
            obs=book["devices"][flags[1]]
            if obs["list"].startswith("literal-"):
                assert name=="MTS_ca.bundle" and tab
                count[obs["list"]]+=1
            count["records"]+=1
            count["fields"]+=len(declared)
        assert proof.hexdigest()==page["proof"]
    assert pages==known.keys() and scope==set(range(len(system["groups"])))
    assert len(models)==65 and len(combos)==book["samples"]==168573
    assert all_ids==set(range(len(book["rows"])))
    assert sources==families and len(families)==book["distinct"]==84756
    assert count==Counter(iPad=373,iPhone=378,records=372920,fields=9025328,
                          **{"literal-in":39,"literal-out":10,"Inland_LTE_US.bundle":99,
                             "CarolinaWest_LTE_US.bundle":9}),count
    return count

def policies(system):
    markets={s["key"] for s in read(ASSETS/"MarketEvidence.json")["items"]}
    assert len(markets)==225
    for item in system["groups"]:
        base,ru,by=item["policy"].split("|")
        survey=item["survey"]
        assert survey["count"]==225 and type(survey["imsApn"]) is bool
        assert item["areas"].keys()<=markets
        assert len(base)==len(ru)==len(by)==len(survey["countries"])==31
        assert re.fullmatch(r"[.+-]{8}",item["details"])
        assert survey["general"]=="".join("-" if x=="-" else "+" for x in base)
        assert all(x=="-" or x in ("wic" if i in (3,4) else "4l" if i==22 else "01")
                   for i,x in enumerate(base))
        regional=set()
        for flags,extra in item["areas"].values():
            assert flags.strip("-") or extra.strip(".")
            assert re.fullmatch(r"[-01]{31}",flags) and re.fullmatch(r"[-+.]{2}",extra)
            regional.update(i for i,x in enumerate(flags) if x!="-")
        assert regional<={0,1,2,7,8,9}
        assert survey["countries"]=="".join("+" if i in regional else "-" for i in range(31))
        for name,value in (("Russia",ru),("Belarus",by)):
            assert item["areas"].get(name,["-"*31])[0]==value
    fixed=read(ASSETS/"SystemEvidence.json")
    assert len(fixed["sets"])==41
    for item in fixed["sets"]:
        t=item["target"]
        key="|".join((t["product"],t["hardware"].upper(),t["build"],t["version"]))
        context=system["groups"][system["targets"][key]]
        for k in ("policy","details"):
            assert context[k]==item[k]
        for k in ("imsApn","general"):
            assert context["survey"][k]==item["survey"][k]
        if item["regions"]:
            assert context["survey"]["countries"]==item["survey"]["countries"]
            assert context["areas"]==({} if t["product"].startswith("iPad") else fixed["regions"])


def main():
    categories=read(ASSETS/"ArchiveSystems.json")
    raw=(ASSETS/"ArchiveProfiles.json.gz").read_bytes()
    book=json.loads(gzip.decompress(raw))
    assert hashlib.sha256((ROOT/"engine"/"AppleCatalogs.zip").read_bytes()).hexdigest()==SHA256
    result=verify(book,categories)
    policies(categories)
    print("Archive",hashlib.sha256(raw).hexdigest())
    print(dict(result))
    print("Verified",len(categories["targets"])*225,"regional files and 41 reference catalogs")


if __name__=="__main__":
    main()
