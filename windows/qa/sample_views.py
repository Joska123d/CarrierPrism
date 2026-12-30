"""Reproducible, offline inputs for the WPF Demo adapter.

The lab never reads a user's Data directory. Both the line labels and
session keys below are synthetic. Content comes from the same public guide
as the program. No real device, package, token, or private capture is used.
"""
from __future__ import annotations

import ast
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "app/Assets"
PRODUCT = "iPhone18,1"
BOARDS = """
13,1:D52g 13,2:D53g 13,3:D53p 13,4:D54p 14,4:D16 14,5:D17 14,2:D63
14,3:D64 14,6:D49 15,2:D73 15,3:D74 14,7:D27 14,8:D28 16,1:D83 16,2:D84
15,4:D37 15,5:D38 17,1:D93 17,2:D94 17,3:D47 17,4:D48 17,5:V59 18,1:V53
18,2:V54 18,3:V57 18,5:V159 18,4:D23 19,2:V63 19,4:V68 19,7:V64s 19,3:V64
"""
SAVED = {"1and1_de", "AirGSM", "MegaFon_ru", "MobiCom_mn", "MTN_cy",
         "MTS_ru", "Tele2_ru", "Unknown", "Vodafone_hu"}
LINES = {
    "kOne": dict(kind="SIM", operator="T2", profile="Tele2_ru", mnc="20"),
    "kTwo": dict(kind="eSIM", operator="МегаФон", profile="MegaFon_ru", mnc="02"),
}


def literal(file, name):
    """Read static resources without importing any USB or package module."""
    tree = ast.parse((ROOT / "engine/lib" / file).read_text("utf-8-sig"))
    for item in tree.body:
        if isinstance(item, ast.Assign) and any(isinstance(v, ast.Name) and v.id == name for v in item.targets):
            return ast.literal_eval(item.value)
    raise ValueError(f"Missing resource {name}")


def phone_list():
    names = literal("device_art.py", "MODELS")
    rows = []
    for pair in BOARDS.split():
        number, board = pair.split(":")
        product = "iPhone" + number
        rows.append(dict(product=product, hardware=board+"AP", name=names[product]))
    assert len(rows) == 31 and set(names) == {row["product"] for row in rows}
    return rows


# Separate regression for an old adapter with a smaller field set.
# A missing field must never be shown as an observed negative result.
LEGACY_FIELDS = {
    "VoLTE по умолчанию", "Переключатель VoLTE", "VoWiFi без проверки услуги",
    "Приоритет звонков", "Приоритет в роуминге", "VoWiFi в роуминге", "EVS",
    "5G по умолчанию", "5G Авто по умолчанию", "Выбор 5G в меню",
    "Выбор 4G при 5G", "SMS через IMS в LTE", "SMS через IMS в Wi-Fi",
    "USSD через IMS", "APN интернета", "Режим модема",
}


def sample_catalog(sample, fields, count=0, later=False, partial=False):
    target = sample["target"]
    assert target["product"] == PRODUCT and target["hardware"] == "V53AP"
    saved = {"MobiCom_mn"} if later else SAVED
    lines = {k:dict(**line, version="73.0", mcc="250", identified=True, usable=True, status="готова",
                    native_profile=line["profile"]+" 73.0 или новее") for k,line in list(LINES.items())[:count]}
    rows = []
    for index,file in enumerate(sample["files"]):
        name, version = file["name"], file["version"]
        state = "included" if file["bundled"] else "saved" if name in saved else "cloud"
        compatible = ("универсальные общие настройки" if name in
                      {"Tele2_ru","MegaFon_ru","MTS_ru","MTS_by","life_by","VimpelCom_ru","Tele2_Sberbank_ru"}
                      else "точные настройки V53")
        recommended = []
        notes = {}
        for slot, sim in lines.items():
            text = compatible
            if name == sim["profile"]:
                text = "Активен · " + text
            elif file["bundled"]:
                text = "Проверенная старая версия · " + text
            elif name == "MTN_cy" or name == "Ncell_np" and slot == "kTwo":
                recommended.append(slot)
                text = "★ " + text
            notes[slot] = text
        entries = dict(zip(fields,file["values"],strict=True)) if state != "cloud" else {}
        if partial:
            entries = {k:v for k,v in entries.items() if k in LEGACY_FIELDS}
        rows.append(dict(key=f"{index+1:032x}", name=name, version=version, state=state,
                         eligible=True, source="app" if file["bundled"] else "apple",
                         globalFlag=file["international"], notes=notes, recommended=recommended,
                         compatibility=compatible, features=entries))
    if not lines:
        rows.sort(key=lambda r:r["source"]!="apple")
    total = sum(r["source"]=="apple" for r in rows)
    cached = sum(r["state"]=="saved" for r in rows)
    assert total == (681 if later else 679) and cached == len(saved)
    info = dict(target=target, rows=rows, ready=True,
                summary=dict(total=total,cached=cached,missing=total-cached,errors=0))
    if lines:
        info.update(lines=lines, warning="", handle="qa-handle", session="qa-session")
    return info


def populate(work, *, partial=False):
    out = work/"sample-views"
    out.mkdir(exist_ok=False)
    def emit(name, data):
        file = out/(name+".json")
        file.parent.mkdir(exist_ok=True)
        with file.open("x", encoding="utf-8", newline="\n") as stream:
            json.dump(data, stream, ensure_ascii=False, separators=(",",":"))
    guide = json.loads((ASSETS/"GuideExamples.json").read_bytes())
    builds = json.loads((ASSETS/"Builds.json").read_bytes())
    first, final = guide["snapshots"][:2]
    assert first["target"]["build"]=="24B156" and final["target"]["build"]=="24C69"
    emit("virtual2/hello", dict(models=phone_list(),
         settings=dict(theme="system",compact=False,animations=True,favorites=[]),
         apn=literal("carrier_app.py","APN_HELP_RU"),warning=""))
    for name,count in (("disk",0),("one",1),("device",2)):
        emit("virtual2/"+name,sample_catalog(first,guide["fields"],count,partial=partial))
    emit("virtual2/sets",[dict(product=PRODUCT,hardware="V53AP",build="24B156",ios="27.2.1",
                               count=9,total=679,matched=9,note="Не все записи на диске")])
    before, after = ({r["name"]:r["version"] for r in d["files"] if not r["bundled"]} for d in (first,final))
    changes = [dict(name=name,old=before.get(name,""),new=after.get(name,""),
                    state="absent" if name not in after else "added" if name not in before else "newer")
               for name in sorted(before.keys()|after.keys(),key=str.casefold)
               if before.get(name)!=after.get(name)]
    # Two fixed dates in the release-flow tests simulate the week before
    # and the day after a public release. The RC catalog is a simulation.
    for folder, build, day in (("firstnews315","24C65","2026-12-13"), ("livepubnews","24C69","2026-12-15")):
        stable = build=="24C69"
        target = dict(final["target"],build=build)
        emit(folder+"/latest-catalog",dict(sample_catalog(final, guide["fields"], later=True),target=target,excluded=[]))
        emit(folder+"/diff",dict(target=target,baseline=first["target"],total=len(after),previous=len(before),
             compared=True,items=changes,excluded=[],
             filesUnknown=sum(before.get(n)==version for n,version in after.items())))
        versions = [item for item in builds[PRODUCT] if item["released"]<day]
        for name, latest in ([("stable",build)] if stable else [("stable","24B156"),("preview",build)]):
            choice = next(row for row in versions if row["build"]==latest)
            emit(folder+"/"+name,dict(product=PRODUCT,hardware="V53AP",latest=choice,versions=versions,
                 fresh=True,newer=latest!="24B156",warning="",checked=day+"T09:00:00+00:00",
                 apple="live",archive="live",official=name=="stable",baseline=first["target"]))
    return out/"virtual2"
