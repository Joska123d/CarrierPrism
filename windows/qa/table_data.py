"""Independent check of the actual self-contained, published comparison."""
import base64, hashlib, json, re, sys
from pathlib import Path
from urllib.parse import urlsplit

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "app/Assets"


def expanded(samples):
    initial = {(s["target"]["product"], s["target"]["build"]):s for s in samples}
    matches = json.loads((ASSETS / "GuideMatches.json").read_bytes())
    choices = json.loads((ASSETS / "Builds.json").read_bytes())
    assert len(samples)==len(initial)==19 and len(matches)==22
    complete = list(samples)
    for m in matches:
        src, dst = m["source"], m["target"]
        base = initial[src["product"],src["build"]]
        assert dst["hardware"]==src["hardware"] and dst["product"]==src["product"] and src==base["target"]
        files=[f for f in base["files"] if not f["bundled"]]
        assert len(files)==m["count"]
        signature="\n".join(f["name"]+"@"+f["version"]+"|0" for f in files)
        assert hashlib.sha256(signature.encode()).hexdigest()==m["roster"]
        info, = [r for r in choices[dst["product"]] if r["build"]==dst["build"]]
        assert info["version"]==dst["version"]
        system = "iPadOS" if dst["product"].startswith("iPad") else "iOS"
        device = base["title"].rsplit(" · "+system+" ",1)[0]
        display = info["label"].removesuffix(" · OTA")
        if dst["build"] in ("24D5036h", "24D5036l"): display = "27.4 beta 1"
        title = f"{device} · {system} {display} ({dst['build']})"
        if info["label"].endswith(" · OTA"): title += " · OTA"
        complete.append(dict(title=title,files=files,target=dst,
                             equivalent=src["product"]+"/"+src["build"]))
    return complete


def unpack_guide(data,web):
    # Reconstruct the client payload independently of the packaging code.
    assert data["schema"]==2
    notes=data["paragraphs"]
    vectors=data["vectors"]
    assert notes and len(notes)==len(set(notes))
    assert vectors and len(vectors)==len(set(map(tuple,vectors)))
    for row in data["pool"]:
        assert all(type(i) is int and i in range(len(notes)) for i in row[4])
        row[4]="\n".join(notes[i] for i in row[4])
    used=set()
    key="ids" if web else "indices"
    for record in data["catalogs"] if web else data["maps"].values():
        assert all(type(i) is int and i in range(len(vectors)) for i in record[key])
        used.update(record[key])
        record[key]=[list(vectors[i]) for i in record[key]]
    assert len(used)==len(vectors)
    return data


def check(path):
    html = path.read_text("utf-8")
    assert html.count("<script") == 2 and html.count("<style>") == 1
    assert "connect-src 'none'" in html and "default-src 'none'" in html
    assert not re.search(r"<(?:script|link|img|iframe|object)\b[^>]*\b(?:src|href)\s*=", html, re.I)
    for tag in ("style", "script"):
        payload = html.split("<" + tag + ">")[1].split("</" + tag + ">")[0]
        fingerprint = base64.b64encode(hashlib.sha256(payload.encode()).digest()).decode()
        assert tag + "-src 'sha256-" + fingerprint + "'" in html, tag
    data = unpack_guide(json.loads(html.split(' id="records">')[1].split("</script>")[0]), True)
    sources = json.loads((ASSETS / "ProfileGuide.json").read_bytes())
    original = json.loads((ASSETS / "GuideExamples.json").read_bytes())
    samples = [*original["snapshots"]]
    samples.extend(json.loads(f.read_bytes()) for f in (ASSETS / "Guides").glob("*.json"))
    samples = expanded(samples)
    cases = {(f["target"]["product"], f["target"]["build"]): f for f in samples
             if f["target"]["product"].startswith("iPhone")}
    assert len(cases) == len(data["s"]) == 37
    assert sorted(data["order"]) == list(range(31)) and data["fields"] == original["fields"]
    assert len(data["ops"]) == 13 and data["ops"] == [o for o in sources["entries"] if o["id"] != "other"]
    assert html.count(sources["date"]) == 2, "stale guide timestamp"
    assert all(o["voicePolicy"] for o in data["ops"])
    manuals = {o["id"]: o["manualApn"] for o in data["ops"] if o.get("manualApn")}
    assert len(manuals) == 9
    for ident, memo in manuals.items():
        assert memo["network"] == ident and memo["scope"] and memo["refs"]
        assert all(ref in data["sources"] for ref in memo["refs"])
    assert "cellular" not in manuals["mega"] and manuals["mega"]["modem"] == "internet"
    assert manuals["t2"]["cellular"] == manuals["t2"]["modem"] == "internet"
    assert "modem" not in manuals["gpb"] and "modem" not in manuals["yota"]
    assert "login" not in manuals["rt"] and manuals["t2"]["login"] == ""
    logo_names = {op['id'] for op in data["ops"]}
    assert set(data["logos"]) == logo_names
    for name in sorted(logo_names):
        assert base64.b64decode(data["logos"][name].split(",")[1], validate=True) == next((ASSETS / "Operators").glob(name + ".*")).read_bytes()
    assert data["fieldLinks"] == sources["fieldLinks"]
    assert data["sources"].keys() == {r for o in data["ops"] for r in o["refs"]} | {r["source"] for r in data["fieldLinks"]}
    for kind,slots in (("iPhone", range(31)),("iPad", data["tablet"])):
        general=[r for r in data["fieldLinks"] if not r["name"] and r["platform"]==kind]
        assert sorted(i for r in general for i in r["fields"])==sorted(slots)
        for r in general:
            assert urlsplit(data["sources"][r["source"]]["url"]).hostname=="support.apple.com"
    assert all(r["platform"] in ("iPhone","iPad") and r["fact"] and r["hint"]
               for r in data["fieldLinks"] if r["name"])
    for key, entry in data["sources"].items():
        link = urlsplit(entry["url"])
        assert entry == sources["sources"][key] and link.scheme == "https" and link.hostname
        assert not link.username and not link.password
    print("PASS CSP and offline assets, 13 operators,", len(data["sources"]), "source links")
    allowed = {key.split("@")[0] for op in data["ops"]
               for key in [op["native"], *[v["key"] for v in op["choices"]]] if key}
    records = missing = decisions = 0
    assert data.get("start") == 9 and data["s"][9]["target"]["build"] == "24C101"
    assert data["s"][1]["target"]["build"] == "24C69"
    requested = sorted({key for op in data["ops"]
                        for key in [op["native"], *[v["key"] for v in op["choices"]]] if key})
    for item in data["s"]:
        ident = (item["target"]["product"], item["target"]["build"])
        expected = cases.pop(ident)
        assert item["target"] == expected["target"] and item["title"] == expected["title"]
        exact = [f for f in expected["files"] if f["name"] in allowed]
        assert item["files"] == exact and len(exact) >= 10, ident
        assert sorted(item["byKey"]) == requested
        product = item["target"]["product"]
        model = item["title"].split(" · ")[0]
        assert ("t2" in item["scopeWarnings"]) == (model in ("iPhone 12", "iPhone 13", "iPhone 13 Pro", "iPhone SE 3")), product
        assert ("mega" in item["scopeWarnings"]) == (model not in ("iPhone 14", "iPhone 14 Pro")), product
        assert set(item["scopeWarnings"]) <= {"t2", "mega"}
        for op in data["ops"]:
            if op["native"]:
                info = exact[item["byKey"][op["native"]]]
                assert info["values"][14].split(" · ")[0] == op["apn"]
        for key in requested:
            name, _, version = key.partition("@")
            hit = [f for f in exact if f["name"] == name and
                   (f["version"] == version if version else not f["bundled"])]
            assert len(hit) <= 1
            idx = item["byKey"][key]
            if not hit:
                assert idx is None and key == "Telia_dk@68.0"
                missing += 1
            else:
                assert type(idx) is int and idx >= 0 and exact[idx] == hit[0]
            decisions += 1
        assert len({(f["name"], f["version"], f["bundled"]) for f in exact}) == len(exact)
        for f in exact:
            assert len(f["values"]) == 31 and all(isinstance(s, str) for s in f["values"])
        records += len(exact)
    assert not cases
    assert missing == 35 and decisions == 740 and records == 709, (missing, decisions, records)
    print("PASS", decisions, "catalogue lookups including", missing, "missing explicit versions")
    print("PASS 13 voice disclaimers, 9 official APN cards, per-model scope, APNs of 9 native bundles")
    print("PASS 37 catalogs,", records, "files,", 31*records, "cells identical to application")


    check_full_catalogue(data, samples)
    check_networks(data)
    check_regions(data, samples)
    check_history(data)
    check_scope(data, {"phone":63738,"tablet":1320,"network":31577,"travel":3905,"offer_5":29201,"offer_v":13323,"offer_w":10741,"offer_l":9335,"offer_m":2435,"offer_p":23})
    assert check_topics(data)==(87494,17889)
    print("PASS 87494 quick readings and 17889 scoped citations")
    print("PASS verified bundle origins",check_kit_origins(data,samples))
    print("PASS independent service details", check_services(data,samples))
    other = check_other_releases(data, samples)
    assert other == (14,41,334,326861,5901), other
    print("PASS", other, "history by exact model, board, release, field and name")
    reject_changes(data, samples)


def check_services(data,samples):
    """No address parsing on the client. Verify every supplemental text by fingerprint."""
    from collections import Counter
    rules=json.loads((ASSETS/"ServiceRecords.json").read_bytes())
    atlas=json.loads((ASSETS/"FieldAtlas.json").read_bytes())
    assert rules["schema"]==1 and len(rules["groups"])==85
    index={}
    for group in rules["groups"]:
        assert set(group)==set("seals actions extra preflight protocol recheck transfer update".split())
        for h in group["seals"]:
            assert h not in index and re.fullmatch(r"[a-f0-9]{64}",h)
            index[h]=group
        assert group["protocol"] in (0,2) and group["transfer"] in (0,1) and group["preflight"] in (0,1)
        assert all(type(v) is int and v in range(10000) for k,v in group.items() if k!="seals")
    assert len(index)==5369
    maps={m["target"]["product"]+"/"+m["target"]["build"]:m for m in atlas["sets"]}
    by_key={s["target"]["product"]+"/"+s["target"]["build"]:s for s in samples}
    seen=set()
    counts=Counter()
    for c in data["catalogs"]:
        chosen=by_key[c["key"]]
        source=chosen.get("equivalent") or c["key"]
        m=maps[source]
        files=by_key[source]["files"]
        assert m["target"]==by_key[source]["target"]
        assert chosen["target"]["hardware"]==m["target"]["hardware"]
        assert chosen["target"]["product"]==m["target"]["product"]
        slots={(r["name"],r["version"],r["bundled"]):n for r,n in zip(files,m["indices"],strict=True)}
        for vector,raw in zip(c["ids"],chosen["files"],strict=True):
            detail=data["pool"][vector[30]]
            text=detail[4]
            part="Для проверки услуг в профиле указан HTTPS."
            if detail[0]!="Адрес скрыт" and "." not in detail[0]:
                assert part not in text
                continue
            assert detail[2] in ("Board","File","Masked") and text.count(part)==1
            assert "://" not in text and "@" not in text
            if detail[2]=="Masked":
                assert "Адрес целиком исключён" in text
                counts["masked"]+=1
            n=slots[raw["name"],raw["version"],raw["bundled"]]
            basis=atlas["kinds"][n]
            words=[m["target"]["product"],m["target"]["hardware"].upper(),m["target"]["build"],
                   raw["name"],raw["version"],str(int(raw["bundled"])),basis,*raw["values"]]
            stamp=hashlib.sha256("\n".join(words).encode()).hexdigest()
            g=index[stamp]
            seen.add(stamp)
            counts["checked"]+=1
            if c["tablet"]:counts["tablet"]+=1
            for key,lead in (("protocol","Версия протокола проверки — "),("extra","Дополнительных адресов — "),
                             ("actions","Записей в перечне действий — "),("update","UpdatePeriod "),
                             ("recheck","ProvisioningRecheckPeriod ")):
                assert re.findall(re.escape(lead)+r"(\d+)",text)==([str(g[key])] if g[key] else [])
            for k,phrase in (("transfer","флаг переноса SIM между платформами"),("preflight","предварительная проверка на исходном устройстве")):
                assert bool(g[k])==(phrase in text)
                if g[k]: counts[k]+=1
    assert seen==set(index)
    assert counts==dict(checked=11568,masked=10,tablet=506,transfer=1373,preflight=618),counts
    return dict(counts)


def check_kit_origins(data,samples):
    """Match the displayed kit rows to both the public readings and the exact device."""
    records=data["kits"]
    assert records==json.loads((ASSETS/"KitOrigins.json").read_bytes())
    builds=json.loads((ASSETS/"Builds.json").read_bytes())
    indexed={}
    for item in records:
        p,name,version=item["product"],item["name"],item["version"]
        key=p,item["hardware"].upper(),name,version
        assert p.startswith("iPhone") and key not in indexed
        firmware,=[f for f in builds[p] if f["build"]==item["build"]]
        assert item["os"]==firmware["version"]==firmware["label"]
        assert item["release"]=="iOS "+item["os"]+" ("+item["build"]+")"
        assert all(re.fullmatch(r"[a-f0-9]{64}",item[k]) for k in ("content","view"))
        indexed[key]=item
    atlas=json.loads((ASSETS/"FieldAtlas.json").read_bytes())
    readings={r["target"]["product"]+"/"+r["target"]["build"]:r for r in atlas["sets"]}
    by_key={s["target"]["product"]+"/"+s["target"]["build"]:s for s in samples}
    matches=[]
    for c in data["catalogs"]:
        chosen=by_key[c["key"]]
        assert chosen["target"]["hardware"]==c["hardware"]
        for n,(row,raw) in enumerate(zip(c["rows"],chosen["files"],strict=True)):
            assert row[3]==int(raw["bundled"])
            if not row[3]:
                continue
            assert not c["tablet"] and not c["verifiedWith"]
            assert row[:2]==[raw["name"],raw["version"]]
            source=readings[c["key"]]
            assert source["target"]==chosen["target"]
            selected=indexed[chosen["target"]["product"],c["hardware"].upper(),row[0],row[1]]
            basis=atlas["kinds"][source["indices"][n]]
            assert isinstance(basis,str) and basis
            projection="\n".join([basis,*raw["values"]]).encode()
            assert hashlib.sha256(projection).hexdigest()==selected["view"]
            matches.append((c["key"],row[0],row[1],selected["release"]))
    assert len(set(matches))==len(matches)==6 and len(set(m[3] for m in matches))==4
    return len(indexed),len({x["content"] for x in records}),len(matches)


def check_other_releases(data, samples):
    """Match the supplemental history independently of the rendered headings."""
    source = data["survey"]
    assert source == json.loads((ASSETS / "VersionEvidence.json").read_bytes())
    assert source["schema"] == 1 and source["columns"] == data["fields"]
    assert source["source"] == hashlib.sha256((ROOT / "engine/AppleCatalogs.zip").read_bytes()).hexdigest()
    devices = json.loads((ASSETS / "Builds.json").read_bytes())
    target = {s["target"]["product"]+"/"+s["target"]["build"]:s["target"] for s in samples}
    catalogs = {c["key"]:c for c in data["catalogs"]}
    assert len(catalogs) == len(target) == 41
    assert all(c["hardware"] == target[c["key"]]["hardware"] for c in catalogs.values())
    notes = source["notes"]
    assert len({tuple(n) for n in notes}) == len(notes)
    assert all(len(n)==2 and len(n[0])<=112 and len(n[1])<=1200 and all(x.strip() for x in n)
               and not re.search(r'[<>{}@]|[0-9]{7,}|://|Нет данных', ''.join(n), re.I) for n in notes)
    visited, known, nodes = set(), set(), set()
    tested = found = surveys = 0
    for series in source["series"]:
        model,board = series["product"],series["hardware"]
        assert (model,board) not in visited
        visited.add((model,board))
        scope,builds = series["scope"],series["builds"]
        assert builds and scope and len(set(scope + builds)) == len(scope) + len(builds)
        surveys += len(builds)
        assert set(scope + builds) <= {s["build"] for s in devices[model]}
        assert all(model+"/"+b not in catalogs for b in builds)
        assert set(scope) == {s["build"] for s in target.values() if s["product"]==model and s["hardware"].upper()==board.upper()}
        assert all(key not in known for key in [(model,code) for code in scope])
        known.update((model,code) for code in scope)
        needed = {}
        for code in scope:
            c = catalogs[model+"/"+code]
            visible = data["tablet"] if c["tablet"] else range(len(data["fields"]))
            for (name,version,_,kit),line in zip(c["rows"],c["ids"],strict=True):
                if kit:
                    continue
                for field in visible:
                    if data["pool"][line[field]][2] == "Omitted":
                        group = needed.setdefault(name,{})
                        group[field] = group.get(field,0) + 1
                        tested += 1
        assert needed.keys() == series["rows"].keys()
        system = "iPadOS" if model.startswith("iPad") else "iOS"
        for name,ids in series["rows"].items():
            assert len(ids)%2==1 and all(type(n) is int for n in ids)
            slots = ids[1::2]
            assert slots == sorted(set(slots)) and set(slots) <= needed[name].keys()
            assert 0<=ids[0]<len(notes)
            assert all(0<=n<len(notes) and n!=ids[0] for n in ids[2::2])
            for n in [ids[0],*ids[2::2]]:
                if (model,n) in nodes:
                    continue
                nodes.add((model,n))
                title,body = notes[n]
                codes = re.findall(r'\(([0-9]{2}[A-Z][0-9]{1,6}[a-z]?)\)(?: · OTA)? · профиль ',body)
                assert codes or "нет подходящего проверенного пакета" in body
                assert len(codes) == body.count(system+" ") and set(codes) <= set(builds)
                if n!=ids[0]:
                    assert "параметр" in title and "может отличаться" in body
            found += sum(needed[name][sid] for sid in slots)
        if model=="iPhone18,1":
            values = series["rows"]["MobiCom_mn"]
            record = notes[dict(zip(values[1::2],values[2::2],strict=True))[24]]
            assert "iOS 26.0 (23A345)" in record[1] and "iOS 26.5.1 (23F81)" in record[1]
    assert set(range(len(notes))) == {n for _,n in nodes}
    return len(visited),len(known),surveys,tested,found


def check_full_catalogue(data, samples):
    """Match the shipped records with both original plists' index and the C# export."""
    from collections import Counter
    import ast
    tree = ast.parse((ROOT / "engine/lib/profile_info.py").read_bytes())
    centers = ast.literal_eval(next(n.value for n in tree.body if isinstance(n,ast.Assign)
                                    and any(isinstance(v,ast.Name) and v.id=="MMS_CENTERS" for v in n.targets)))
    allowed_centers = {a+(" · "+f"{size:,}".replace(",","\u202f")+" Б" if 0<size<=16777216 else "")
                       for a,size,*rest in centers}
    snapshot = unpack_guide(json.loads((ROOT / "dev/GuideReadings.json").read_bytes()), False)
    original = {s["target"]["product"] + "/" + s["target"]["build"]: s for s in samples}
    records = data["catalogs"]
    pool = data["pool"]
    tablet = data["tablet"]
    assert snapshot["fields"] == data["fields"] and snapshot["pool"] == pool
    assert snapshot["briefs"]==data["briefs"] and snapshot["shortcuts"]==data["shortcuts"]
    assert snapshot["related"]==data["related"]
    assert len(records) == len(original) == len(snapshot["maps"]) == 41
    assert len(tablet) == 9 and set(tablet) == {30,7,8,9,10,20,22,14,15}
    assert tablet == snapshot["tablet"]
    assert {rec["key"] for rec in records} == set(original) == snapshot["maps"].keys()
    totals = Counter()
    which = Counter()
    by_slot = Counter()
    for rec in records:
        raw = original[rec["key"]]
        exported = snapshot["maps"][rec["key"]]
        assert rec["title"] == raw["title"] == exported["Title"]
        assert rec["tablet"] is raw["target"]["product"].startswith("iPad")
        source = raw.get("equivalent","")
        assert exported["equivalent"] == source
        assert rec["verifiedWith"] == (original[source]["title"] if source else "")
        assert rec["ids"] == exported["indices"]
        assert len(rec["rows"]) == len(rec["ids"]) == len(raw["files"])
        assert len({tuple(row) for row in rec["rows"]}) == len(rec["rows"])
        for row, vector, f in zip(rec["rows"],rec["ids"],raw["files"],strict=True):
            assert row[:2] == [f["name"], f["version"]] and row[3] == int(f["bundled"])
            assert row[2].strip() and row[2] not in ("Нет данных","Неизвестно","—")
            if f["international"] is True:
                assert row[2] == "Международный"
            which[rec["tablet"]] += 1
            assert len(vector) == len(f['values']) == 31
            for slot, token in enumerate(vector):
                assert type(token) is int and token in range(len(pool))
                value, source, kind, key, why, neighbour = pool[token]
                assert value.strip() and key.strip() and source.strip() and why.strip()
                assert all(isinstance(s,str) and "Нет данных" not in s for s in pool[token])
                if kind in ("File","Board","Masked"):
                    assert value == f["values"][slot]
                if kind == "Omitted":
                    assert value not in ("Включено","Выключено","Да","Нет","—","Неизвестно")
                if kind == "Masked":
                    assert slot == 30 and value == "Адрес скрыт" and "@" not in why and "://" not in why
                    assert neighbour in ("Есть адрес с пробельным символом","Есть адрес с закрытой частью")
                elif kind == "System" and neighbour:
                    assert slot == 0 and not rec["tablet"] and source == "В ОС"
                    assert value == "Выключено" and neighbour.startswith("Файл региона · ")
                    assert neighbour.endswith(" · включено") and "HomeBundleIdentifier" in why
                elif slot == 26 and kind in ("File","Board"):
                    assert value == "Есть" and neighbour in allowed_centers
                    assert "Адрес показан как текст" in why and "@" not in neighbour
                elif neighbour:
                    assert kind == "Omitted"
                if kind == "Omitted" and (not rec["tablet"] or slot in tablet):
                    assert neighbour.strip() and neighbour not in ("—","Неизвестно","Нет данных")
                totals[kind] += 1
                by_slot[slot] += 1
    assert set(totals) == {"System","Region","File","Board","Omitted","Conditional","Companion","Masked"}
    assert which[False] == 25172 and which[True] == 1246, which
    assert all(count == 26418 for count in by_slot.values()) and len(by_slot) == 31
    for s in data["s"]:
        rec = records[s["atlas"]]
        assert rec["title"] == s["title"] and not rec["tablet"]
        for anchor,raw in zip(s["reads"],s["files"],strict=True):
            assert original[rec["key"]]["files"][anchor] == raw
    print("PASS 41 desktop datasets,", sum(which.values()), "exact files,", sum(totals.values()),
          "cells, 31 iPhone fields and 9 iPad data fields visible")
    return totals


def check_networks(data):
    net = data['directory']
    assert net == json.loads((ASSETS / "CarrierNetworks.json").read_bytes())
    assert len(net["facts"]) == 571 and len(net["markets"]) == 196 and len(net["profiles"]) == 505
    assert net["dates"].keys() == {"108048","109510","109518","109520","109526","118609"}
    assert "Tele2_ru" not in net["profiles"] and "MegaFon_ru" not in net["profiles"]
    assert sum(len(f["offers"]) for f in net["facts"]) == 2894
    for f in net["facts"]:
        assert f["article"] in net["dates"] and f["code"] in net["markets"]
        assert f["offers"] and not (set(f["offers"]) - set("vw5lpmerfcsh"))
    for name in net["profiles"]:
        assert type(net["profiles"][name]) is int and net["profiles"][name] in range(len(net["facts"]))
    assert net["facts"][net["profiles"]["MobiCom_mn"]]["code"] == "MN"
    assert net["facts"][net["profiles"]["MTS_by"]]["code"] == "BY"
    assert net["facts"][net["profiles"]["MTS_ru"]]["code"] == "RU"
    print("PASS exact Apple iPhone directory, 505 associations, 2894 positive facts")
    ipad = data["tabletDirectory"]
    assert ipad == json.loads((ASSETS / "TabletNetworks.json").read_bytes())
    assert len(ipad["facts"]) == 202 and len(ipad["profiles"]) == 194 and len(ipad["markets"]) == 74
    assert set(ipad["dates"]) == {"101586", "118626", "118628", "106344", "109502"}
    assert ipad["facts"][ipad["profiles"]["MegaFon_ru"]]["code"] == "RU"
    assert sum(len(f["offers"]) for f in ipad["facts"]) == 1103
    assert not set(ipad["dates"]) & set(net["dates"])
    assert "MTN_cy" not in ipad["profiles"] and "Tele2_ru" not in ipad["profiles"]
    assert all(f["article"] in ipad["dates"] and f["code"] in ipad["markets"]
               and set(f["offers"]) <= set("5cefilpqu") for f in ipad["facts"])
    print("PASS exact Apple iPad directory, 194 associations, 1103 positive facts")


def check_regions(data, samples):
    """Independently resolve references in the matching primary file order."""
    from collections import Counter
    evidence = json.loads((ASSETS / "SystemEvidence.json").read_bytes())
    layer = json.loads((ASSETS / "FieldAtlas.json").read_bytes())
    world = json.loads((ASSETS / "MarketEvidence.json").read_bytes())
    check = data["countries"]
    assert check == dict(directory=world, policy=evidence["regions"], extra=evidence["additional"])
    assert len(world["items"]) == 225 and len(world["providers"]) == 238
    assert len(evidence["regions"]) == 18 and all(k in {r["key"] for r in world["items"]}
                                                 for k in evidence["regions"])
    def code(t): return t["product"] + "/" + t["build"]
    ordered = {code(s["target"]):s for s in samples}
    territorial = {code(s["target"]) for s in evidence["sets"] if s["regions"]}
    assert len(territorial)==36
    original = {}
    for entry in layer["sets"]:
        key = code(entry["target"])
        files = ordered[key]["files"]
        observed = original[key] = {}
        for profile,num in zip(files,entry["indices"],strict=True):
            tags = layer["kinds"][num].split("|")[2].split(",")
            pointers = [int(x[4:]) for x in tags if x.startswith("home")]
            if not pointers:
                # The only weaker references in this series are two South
                # African SIM ranges. Neither is an explicit home pointer.
                prefixes = [v for v in tags if v.startswith("market")]
                if prefixes:
                    assert prefixes == ["market655"] and world["providers"]["655"] == "ZA"
                    pointers = ["ZA"]
            assert len(pointers) <= 1
            edition = (profile["name"], profile["version"], int(profile["bundled"]))
            assert edition not in observed
            observed[edition] = pointers[0] if pointers else None
    observed = Counter()
    for rec in data["catalogs"]:
        if rec["key"] not in territorial:
            assert rec["homes"] is None
            continue
        source = original[ordered[rec["key"]].get("equivalent") or rec["key"]]
        for row,home in zip(rec["rows"],rec["homes"],strict=True):
            assert source[(row[0], row[1], row[3])] == home
            if type(home) is int:
                assert 0 <= home < len(world["items"])
                observed["direct"]+=1
            elif home is None:
                observed["none"]+=1
            else:
                assert home=="ZA"
                observed["code"]+=1
    assert observed == {"direct":21703,"code":4,"none":1295}
    print("PASS 36 firmware contexts, 225 regions, 21703 literal references, 4 MCC observations")


def check_history(data):
    """Counts include neither mapped example aliases, other platforms nor kit data."""
    from collections import Counter
    totals,seen = Counter(), Counter()
    counts = Counter()
    for rec in data["catalogs"]:
        if rec["verifiedWith"]:
            continue
        for row,ids in zip(rec["rows"],rec["ids"],strict=True):
            if row[3]:
                continue
            key = rec["tablet"],row[0]
            totals[key]+=1
            seen.update((key,i) for i,x in enumerate(ids) if data["pool"][x][2] in ("File","Board"))
    evidence = json.loads((ASSETS / "SystemEvidence.json").read_bytes())
    scopes = {r["target"]["product"]+"/"+r["target"]["build"]:r["survey"] for r in evidence["sets"]}
    assert len(scopes)==41 and Counter(x["count"] for x in scopes.values())=={225:36,2:5}
    facts = json.loads((ASSETS / "ProfileGuide.json").read_bytes())["fieldLinks"]
    named={(r["platform"]=="iPad",r["name"],i):r for r in facts if r["name"] for i in r["fields"]}
    suffixes=Counter()
    for rec in data["catalogs"]:
        scope = scopes[rec["key"]]
        expected_scope = "файлах России и Беларуси" if scope["count"]==2 else "225 региональных файлах"
        slots = data["tablet"] if rec["tablet"] else range(31)
        for row,ids in zip(rec["rows"],rec["ids"],strict=True):
            key = rec["tablet"],row[0]
            for i in slots:
                value,source,kind,path,note,near = data["pool"][ids[i]]
                counts["visible"]+=1
                if "EVS Primary · возможные сочетания" in note:
                    assert i==6 and not rec["tablet"] and kind in ("File","Board")
                    assert "3GPP TS 26.445" in note and "Приложение не читает параметры разговора." in note
                    assert ("тоже нет ch-aw-recv" in note)==("Резервирование при приёме — не задано в файле" in note)
                    counts["evs"]+=1
                    if "тоже нет ch-aw-recv" in note:counts["omittedSDP"]+=1
                    if "нет точного совпадения" in note:
                        assert row[0]=="Altice_LTE_US" and "Битрейт 3,2 кбит/с" in note
                        counts["unusual"]+=1
                if "В AudioCodecs одна запись." in note:
                    assert i==6 and kind=="Omitted" and "задан кодек AMR" in note
                    counts["amr"]+=1
                if "Все флаги в IMSConfig.SMS.SupportedDomains" in note:
                    assert i in (11,12,23,24) and "Маршрут конкретного SMS" in note
                    counts["sms"]+=1
                    if kind=="Omitted":counts["smsOther"]+=1
                if "Проверено записей с type-mask" in note:
                    assert i in (14,15,25) and "Наличие услуги на тарифе проверяется отдельно." in note
                    counts["apn"]+=1
                    if kind=="Omitted":counts["apnOther"]+=1
                if path=="WiFiOperatorNameSuffix":
                    assert kind=="Companion" and source=="Суффикс" and i==16 and "окончание" in note
                    suffixes[value]+=1
                if kind=="System" and near:
                    counts["contrast"]+=1
                if kind!="Omitted":
                    continue
                copies = seen[key,i] if not row[3] else 0
                expected = "Для сравнения в гиде" in note
                assert expected == bool(copies)
                if expected:
                    assert "не применяется" in note and row[0] in note
                    counts["witnesses"]+=1
                elif row[3]:
                    counts["kit"]+=1
                    assert "В гиде проверены все примеры" not in note and "В единственном примере" not in note
                elif totals[key]==1:
                    assert "В единственном примере этого профиля в гиде параметр тоже не задан." in note
                    counts["one"]+=1
                else:
                    n=totals[key]
                    assert n>1 and f"В гиде проверены все примеры этого профиля для той же платформы ({n} из {n})." in note
                    counts["history"]+=1
                assert near.strip() and not near.startswith("В гиде ·")
                assert f"В Default.bundle и {expected_scope} " in note
                counts["scope"]+=1
                rule=named.get((rec["tablet"],row[0],i)) if not row[3] else None
                if rule and rule.get("highlight"):
                    assert near==rule["hint"]
                if rule and rule["hint"]==near:
                    assert rule["fact"] in note
                    counts["operator"]+=1
                assert not near.startswith(("Проверены ОС","В ОС, РФ"))
                if near.startswith("Apple ·") and rec["tablet"]:
                    assert i==30 and not row[3]
                    ref = data["tabletDirectory"]
                    match = ref["facts"][ref["profiles"][row[0]]]
                    assert "e" in match["offers"] and "eSIM для iPad" in near
                    assert match["article"] in note and match["name"] in note
                    counts["tabletPlan"]+=1
                elif near.startswith(("Apple ·","В перечне Apple","У Apple нет")):
                    assert i in (6,18,28,29) and not rec["tablet"] and not row[3]
                    ref = data["directory"]
                    match = ref["facts"][ref["profiles"][row[0]]]
                    has_service = ("v" if i in (6,18) else "m") in match["offers"]
                    assert has_service == near.startswith("Apple ·")
                    assert match["article"] in note and match["name"] in note
                    counts["apple" if has_service else "unlisted"]+=1
    assert counts=={"visible":791546,"witnesses":12795,"contrast":192,"scope":326918,"tabletPlan":28,
                    "apple":650,"unlisted":12093,"operator":14203,"history":312302,"one":1764,"kit":57,
                    "amr":254,"apn":40322,"sms":31672,"apnOther":10388,"smsOther":17409,
                    "evs":9872,"omittedSDP":2250,"unusual":37},counts
    assert suffixes=={"WiFiCall":111,"WiFi":111,"Wi-Fi":69,"WLAN Call":64,"WiFi Call":64,
                      "VoWiFi":32,"WiFi Calling":37},suffixes
    print("PASS 791546 visible cells, 12795 examples, 192 different defaults, separate Apple listings, 326918 scopes, 488 suffixes")


def check_scope(data, expected=None):
    """Match operator and country independently, without using the displayed verdict."""
    from collections import Counter
    rules={(r["platform"]=="iPad",r["name"],i):r for r in data["fieldLinks"] if r["name"] for i in r["fields"]}
    assert len(rules)==sum(len(r['fields']) for r in data['fieldLinks'] if r['name'])
    mapping={i:flag for flag,ids in {"w":[2,3,4,5,12,16,17],"v":[0,1,6,18,21],"5":[7,8,9,10,19,23],
            "p":[15],"m":[28,29],"l":[20,22]}.items() for i in ids}
    featured=Counter()
    for rec in data["catalogs"]:
        tablet=rec["tablet"]
        book=data["tabletDirectory" if tablet else "directory"]
        for row,ids in zip(rec["rows"],rec["ids"],strict=True):
            name=row[0]
            idx=book["profiles"].get(name)
            item=book["facts"][idx] if idx is not None and not row[3] else None
            for i in (data["tablet"] if tablet else range(31)):
                value,source,kind,path,note,near=data["pool"][ids[i]]
                rule=rules.get((tablet,name,i)) if not row[3] else None
                limited=rec["key"].startswith("iPad13,2/") and i in (7,8,9,10)
                if limited:
                    assert tablet and "Меню 5G на нём искать не нужно" in note
                if rule:
                    if row[2]=="Международный":assert rule.get("travel")
                    if rule.get("travel"):
                        assert rule["platform"]=="iPhone" and not row[3]
                        featured["travel"]+=1
                    assert rule["fact"] in note,(name,i,kind,note[:210])
                    assert "В сети оператора для собственной SIM" not in note
                    featured["network"]+=1
                elif kind=="Omitted":
                    active="В сети оператора для собственной SIM" in note
                    match=bool(not limited and item and i in mapping and mapping[i] in item['offers'] and "Apple" not in near)
                    assert active==match,(name,i,item and item["offers"],near,kind)
                    if match:
                        assert "Справка Apple для "+("iPad" if tablet else "iPhone") in note
                        assert item["name"] in note and "статья "+item["article"]+" " in note
                        featured["tablet" if tablet else "phone"]+=1
                        featured["offer_"+mapping[i]]+=1
    print("Network-specific facts and related listings",featured)
    if expected is not None:
        assert featured==expected,featured
    return featured


def check_topics(data):
    """No inheritance from another column, device, carrier or general advice."""
    from collections import Counter
    assert data["related"]
    for ix,text in data["related"].items():
        target=data["pool"][int(ix)]
        assert target[2]=="Omitted" and target[5] and text and target[5]!=text
        assert "Связанная настройка · "+text in target[4]
    entries=data["briefs"]
    links=data["shortcuts"]
    lookup={tuple(vector):ids for vector,ids in zip(data["vectors"],links,strict=True)}
    assert len(lookup)==len(links)==2310 and len(entries)==1499
    references={(t["platform"],t["name"],field):t for t in data["fieldLinks"] if t["name"] for field in t["fields"]}
    pool=data["pool"]
    labs={14:("APN",),30:("eSIM","Перенос SIM"),12:("RCS",),15:("Bluetooth",),0:("Начало звонка",)}
    counts=Counter()
    cited=Counter()
    used=set()
    for catalog in data["catalogs"]:
        device="iPad" if catalog["tablet"] else "iPhone"
        for meta,vector in zip(catalog["rows"],catalog["ids"],strict=True):
            ids=lookup[tuple(vector)]
            fields=set()
            for n in ids:
                assert type(n) is int and n in range(len(entries))
                field,label,tip,local,note,key=entries[n]
                assert field not in fields and label in labs[field] and tip.endswith(".")
                assert not catalog["tablet"] or field in (14,30,15)
                fields.add(field)
                used.add(n)
                assert local.strip() or note.strip()
                counts[device,field]+=1
                reading=pool[vector[field]]
                if field==14:
                    def short(i):
                        item=pool[vector[i]]
                        assert item[2] not in ("Masked","Unavailable")
                        return (item[1]+" · " if item[2] in ("Companion","Conditional","Region","System") else "")+item[0]
                    assert local.splitlines()==["Интернет · "+short(14),"Раздача · "+short(15)]
                else:
                    assert local in reading[4] and reading[2]!="Unavailable"
                    if field==15: assert "Лимит подключений по Bluetooth" in local
                    if field==12: assert "RCS" in local and "Это параметры файла" in local
                    if field==0: assert "CSFB относится" in local
                    if field==30: assert ("eSIM" in note+local)==(label=="eSIM")
                if not note:
                    assert not key
                    continue
                assert not meta[3] and field in (14,30) and key in data["sources"]
                item=references.get((device,meta[0],field))
                if not item and field==14:
                    item=references.get((device,meta[0],15))
                assert item and (meta[2]!="Международный" or item.get("travel"))
                assert note==item["fact"] and key==item["source"]
                assert note in reading[4] or field==14 and note in pool[vector[15]][4]
                cited[device,field]+=1
            assert 14 in fields
    assert used==set(range(len(entries)))
    assert counts=={("iPhone",14):25172,("iPad",14):1246,("iPhone",15):23989,("iPad",15):1156,
        ("iPhone",12):3991,("iPhone",30):17367,("iPad",30):782,("iPhone",0):13791},counts
    assert cited=={("iPhone",30):16526,("iPad",30):696,("iPhone",14):661,("iPad",14):6},cited
    return sum(counts.values()),sum(cited.values())


def reject_changes(data,samples):
    """Each fault is undone in memory. The guide and all source files stay intact."""
    checked = 0
    def expect_failure(host, key, wrong, callback):
        nonlocal checked
        original = host[key]
        assert original != wrong
        try:
            host[key] = wrong
            try:
                callback()
            except (AssertionError, KeyError, ValueError):
                checked += 1
                return
            raise RuntimeError("Mutated field was accepted")
        finally:
            host[key] = original

    def all_fields():
        check_full_catalogue(data, samples)
    atlas = data["catalogs"][0]
    linked = next(rec for rec in data["catalogs"] if rec["verifiedWith"])
    expect_failure(linked, "verifiedWith", "другая сборка", all_fields)
    expect_failure(atlas, "key", data["catalogs"][1]["key"], all_fields)
    expect_failure(atlas, "tablet", not atlas["tablet"], all_fields)
    expect_failure(atlas["rows"][0], 1, "other", all_fields)
    expect_failure(atlas["ids"][0], 0, -1, all_fields)
    expect_failure(data["pool"][0], 0, "Нет данных", all_fields)
    expect_failure(data["pool"][2], 4, "", all_fields)
    expect_failure(data["s"][0]["reads"], 0, data["s"][0]["reads"][1], all_fields)
    expect_failure(data["directory"]["profiles"],"MTS_by",data["directory"]["profiles"]["MTS_ru"],
                   lambda: check_networks(data))
    expect_failure(data["countries"]["directory"]["providers"], "655", "RU", lambda: check_regions(data,samples))
    sample = next(rec for rec in data["catalogs"] if rec["homes"])
    expect_failure(sample["homes"],0,255,lambda: check_regions(data,samples))
    counter = next(r for r in data["pool"] if r[5].startswith("t2 · до"))
    expect_failure(counter,5,"В гиде · задано в 2 из 999",lambda: check_history(data))
    expect_failure(counter,4,counter[4].replace("Default.bundle","x.bundle"),lambda: check_history(data))
    unlisted = next(r for r in data["pool"] if r[5].startswith("В перечне Apple"))
    expect_failure(unlisted,5,"Apple · VoLTE у оператора",lambda: check_history(data))
    local = next(z for z in data["pool"] if "при ручной настройке iphone 14" in z[4].lower() and z[3]=="MMS.MMSC")
    expect_failure(local,4,"чужая инструкция",lambda: check_scope(data))
    offer = next(z for z in data["pool"] if "В сети оператора для собственной SIM" in z[4])
    expect_failure(offer,4,offer[4].replace("статья ","другая "),lambda: check_scope(data))
    ipad = next(z for z in data["pool"] if "В сети оператора для собственной SIM" in z[4] and "Справка Apple для iPad," in z[4])
    expect_failure(ipad,4,ipad[4].replace("для iPad","для iPhone"),lambda: check_scope(data))
    suffix=next(z for z in data["pool"] if z[3]=="WiFiOperatorNameSuffix")
    expect_failure(suffix,0,"VoLTE-LTE",lambda: check_history(data))
    examples=next(z for z in data["pool"] if "В гиде проверены все примеры" in z[4])
    expect_failure(examples,4,examples[4].replace("В гиде проверены все примеры","x"),lambda: check_history(data))
    limited=next(z for z in data["pool"] if "Меню 5G на нём искать не нужно" in z[4])
    expect_failure(limited,4,limited[4].replace("Меню 5G","Меню LTE"),lambda: check_scope(data))
    for feature in ["В AudioCodecs одна запись.","Все флаги в IMSConfig.SMS.SupportedDomains","Проверено записей с type-mask"]:
        sample=next(z for z in data["pool"] if feature in z[4])
        expect_failure(sample,4,sample[4].replace(feature,"x"),lambda: check_history(data))
    travel=next(r for r in data["fieldLinks"] if r["name"]=="Simly" and r["travel"])
    expect_failure(travel,"travel",False,lambda: check_scope(data))
    speech=next(z for z in data["pool"] if "тоже нет ch-aw-recv" in z[4])
    expect_failure(speech,4,speech[4].replace("тоже нет ch-aw-recv","выключено"),lambda:check_history(data))
    odd=next(z for z in data["pool"] if "нет точного совпадения" in z[4])
    expect_failure(odd,4,odd[4].replace("Битрейт 3,2","Битрейт 13,2"),lambda:check_history(data))
    def quick():
        check_topics(data)
    apn=next(row for row in data["briefs"] if row[0]==14 and row[3].startswith("Интернет · internet.tele2.ru"))
    phone=next(row for row in data["briefs"] if row[5]=="setupSIMiPhone")
    pad=next(row for row in data["briefs"] if row[5]=="setupSIMiPad")
    setup=next(row for row in data["briefs"] if row[0]==0)
    expect_failure(apn,3,apn[3].replace("internet.tele2.ru","internet",1),quick)
    expect_failure(phone,5,pad[5],quick)
    expect_failure(pad,4,phone[4],quick)
    expect_failure(setup,1,"RCS",quick)
    rcs=next(row for row in data["briefs"] if row[0]==12)
    expect_failure(rcs,3,"",quick)
    expect_failure(data["shortcuts"],0,[],quick)
    expect_failure(data["shortcuts"],1,data["shortcuts"][1]*2,quick)
    expect_failure(data["related"],next(iter(data["related"])),"Придуманное свойство",quick)
    def past():
        check_other_releases(data, samples)
    record = next(s for s in data["survey"]["series"] if s["product"]=="iPhone18,1")
    expect_failure(data["catalogs"][0],"hardware","other",past)
    expect_failure(record,"hardware","unknown",past)
    expect_failure(record,"builds",record["builds"]+record["scope"][:1],past)
    expect_failure(record["rows"]["MobiCom_mn"],1,17,past)
    expect_failure(record["rows"]["MobiCom_mn"],2,-1,past)
    expect_failure(data["survey"]["notes"][0],1,"",past)
    expect_failure(data["survey"],"source","f"*64,past)
    def kit_checks():
        check_kit_origins(data,samples)
    chosen=next(c for c in data["catalogs"] if c["key"]=="iPhone18,1/24C69")
    bundle=next(row for row in chosen["rows"] if row[3] and row[0]=="MTN_cy")
    expect_failure(chosen,"hardware","Other",kit_checks)
    expect_failure(chosen,"tablet",True,kit_checks)
    expect_failure(chosen,"verifiedWith","iOS 27.1",kit_checks)
    expect_failure(bundle,0,"MTS_ru",kit_checks)
    expect_failure(bundle,1,"74.0",kit_checks)
    expect_failure(bundle,3,0,kit_checks)
    expect_failure(data["kits"][0],"release","iOS 27.3",kit_checks)
    expect_failure(data["kits"][0],"view","0"*64,kit_checks)
    expect_failure(data["kits"][0],"content","f"*64,kit_checks)
    expect_failure(data,"kits",data["kits"]+data["kits"][:1],kit_checks)
    def details():
        check_services(data,samples)
    hidden=next(z for z in data["pool"] if z[2]=="Masked" and "UpdatePeriod 72" in z[4])
    expect_failure(hidden,4,hidden[4].replace("UpdatePeriod 72","UpdatePeriod 24"),details)
    expect_failure(hidden,4,hidden[4]+" @",details)
    expect_failure(hidden,4,hidden[4].replace("HTTPS.","HTTP."),details)
    transfer=next(z for z in data["pool"] if "флаг переноса SIM между платформами" in z[4] and z[3]=="CarrierEntitlements.ServerAddress")
    expect_failure(transfer,4,transfer[4].replace("между платформами","между странами"),details)
    assert checked == 55
    print("PASS", checked, "mutations rejected including wrong scope, file, column and network")


def fixture_cases():
    # Validate selection on partial future catalogues, independently of the bundled examples.
    from runpy import run_path
    logic = run_path(str(ROOT / "dev" / "table82.py"))
    lookup = logic["resolved"]
    standard = {"name":"Case_tr", "version":"9.2", "bundled":False}
    shipped = dict(standard, version="8.1", bundled=True)
    for mixed in ([standard, shipped], [shipped, standard]):
        assert mixed[lookup(mixed, "Case_tr")] == standard
        assert mixed[lookup(mixed, "Case_tr@8.1")] == shipped
        assert mixed[lookup(mixed, "Case_tr@8.1@kit")] == shipped
        assert lookup(mixed, "Case_tr@9.2@kit") is None
        assert lookup(mixed, "Case_tr@8") is None
        assert lookup(mixed, "Case_tr@") is None
        assert lookup(mixed, "Case_tr@kit") is None
        assert lookup(mixed, "Case_tr@@kit") is None
        assert lookup(mixed, "Other_tr") is None
    assert lookup([shipped], "Case_tr") is None
    assert lookup([standard, standard], "Case_tr@9.2") is None
    assert lookup([standard, standard, shipped], "Case_tr") is None
    assert lookup([shipped, dict(shipped, bundled=False)], "Case_tr@8.1") == 1
    assert lookup([shipped, dict(shipped, bundled=False)], "Case_tr@8.1@kit") == 0
    assert lookup([shipped, shipped], "Case_tr@8.1@kit") is None
    assert lookup([shipped], "Case_tr@@kit") is None
    assert lookup([shipped], "Case_tr@8.1@kit@kit") is None
    assert lookup([dict(shipped, bundled=False), standard], "Case_tr") is None
    assert lookup([], "") is None
    default = logic["first_stable"]
    def edition(version, build="Q1", suffix=""):
        return dict(target=dict(version=version, build=build),
                    title=f"iPhone · iOS {version}{suffix} ({build})")
    beta = edition("29", "B1", " beta 3")
    rc = edition("29", "B2", " RC")
    minor = edition("27.9.4")
    major = edition("27.10")
    assert default([beta, rc, minor, major, major]) == 3
    assert default([major, beta, minor]) == 0
    assert default([beta, rc, minor]) == 2
    assert default([rc, beta]) == 0
    print("PASS exact versions, no implicit kit or duplicate guess, stable numeric selection")


if __name__ == "__main__":
    check(Path(sys.argv[1]))
    fixture_cases()
