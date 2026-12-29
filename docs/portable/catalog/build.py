"""Build the portable, offline compatibility viewer from CarrierPrism assets.

With CPython 3.11+ run python -B docs/portable/catalog/build.py <output.html>.
Only the Python standard library is needed. No personal data or network access.
"""
from pathlib import Path
import base64
import hashlib
import json
import re
import io
import struct
import xml.etree.ElementTree as ET
import sys
import zipfile

HERE = Path(__file__).parent.resolve()
WINDOWS = HERE.parents[2] / "windows"
VERSION = ET.parse(WINDOWS / "app/CarrierSelector.csproj").findtext("./PropertyGroup/Version")
PARTIAL = "iPad13,2_j308_22C5125e"


def reference_counts(path, pin_path):
    """Read the same pinned byte stream as the engine, check all table joins."""
    raw = path.read_bytes()
    pin = re.findall(r'^SHA256 = "([0-9a-f]{64})"$', pin_path.read_text("utf-8-sig"), re.M)
    if pin != [hashlib.sha256(raw).hexdigest()]:
        raise ValueError("The reference resource and engine pin differ")
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        sources = json.loads(archive.read("sources.json"))
        paths = {"names.json", "sources.json", "hashes.bin"} | {"targets/" + k + ".bin" for k in sources}
        if set(archive.namelist()) != paths or len(paths) != len(archive.namelist()):
            raise ValueError("Missing or repeated reference entry")
        names = json.loads(archive.read("names.json"))
        hashes = archive.read("hashes.bin")
        if len(hashes) % 32 or len(names) != len(set(names)):
            raise ValueError("Ambiguous name or truncated fingerprint")
        limit = len(hashes) // 32
        used, counts = set(), {}
        for key in sources:
            buf = archive.read("targets/" + key + ".bin")
            seen = set()
            if not buf or len(buf) % 6:
                raise ValueError("Empty or incomplete table for " + key)
            for name, value in struct.iter_unpack(">HI", buf):
                if name >= len(names) or name in seen or value >= limit:
                    raise ValueError("Invalid reference at " + key)
                seen.add(name)
                used.add(value)
            if key == PARTIAL and (len(seen) != 304 or "MySIM.bundle" in {names[n] for n in seen}):
                raise ValueError("Unexpected change to the historical partial iPad reference")
            counts[key] = len(seen)
        if len(used) != limit or len(set(struct.iter_unpack("32s", hashes))) != limit:
            raise ValueError("Unused or duplicate fingerprint")
        return counts, limit


def sha(s):
    return base64.b64encode(hashlib.sha256(s.encode("utf-8")).digest()).decode("ascii")


def label(row):
    s = row["label"].removesuffix(" · OTA").strip() or row["version"]
    if row["channel"] == "beta" and s.lower() == row["version"] + " beta":
        return row["version"] + " beta 1"
    if s == row["version"] and row["channel"] in ("rc", "beta"):
        return s + (" RC" if row["channel"] == "rc" else " beta")
    return s


def collect():
    read = lambda path: path.read_text("utf-8-sig")
    models = json.loads(read(HERE / "models.json"))
    builds = json.loads(read(WINDOWS / "app/Assets/Builds.json"))
    assert len(models) == len(builds) and set(builds) == {m[0] for m in models}
    radio = read(WINDOWS / "app/Domain/NetworkGuide.cs").split("RadioClass For(")[1]
    lte = set(re.findall(r'"(iPad\d+,\d+)"', radio.split("=>RadioClass.LteOnly")[0]))
    nr = set(re.findall(r'"(i(?:Pad|Phone)\d+,\d+)"', radio.split("=>RadioClass.LteOnly")[1].rsplit("=>RadioClass.FiveG",1)[0]))
    assert len(lte) == 12 and len(nr) == 53 and not lte & nr and lte | nr == set(builds)
    counts, unique = reference_counts(WINDOWS / "engine/AppleCatalogs.zip",
                                      WINDOWS / "engine/lib/carrier_cdn/snapshot_id.py")
    pool, packed, used = {}, [], set()
    for product, board, name in models:
        records = builds[product]
        items = []
        for b in records:
            key = product + "_" + board.removesuffix("AP").lower() + "_" + b["build"]
            source = counts.get(key, 0)
            if source:
                assert key not in used
                used.add(key)
            item = (label(b), b["version"], b["build"], b["channel"], b.get("released") or "", int(b["label"].endswith(" · OTA")))
            items.append([pool.setdefault(item, len(pool)), source, key == PARTIAL])
        assert len({r["build"] for r in records}) == len(records)
        assert any(b["channel"] == "stable" for b in records)
        packed.append([product, board, name, product in nr, items])
    # Every reference must correspond to an actual selectable ProductType, board and build.
    assert used == counts.keys(), sorted(set(counts) - used)[:6]
    assert len(models) == 65 and len(used) == 751 and PARTIAL in used
    assert sum(map(len, builds.values())) == 7571 and sum(counts.values()) == 372920 and unique == 84756
    print("PASS", len(models), "models,", sum(map(len, builds.values())), "build entries,",
          len(pool), "build labels,", len(used), "reference sets,", unique, "unique fingerprints")
    variants = []
    for path in ("RadioVariants.json", "TabletVariants.json"):
        for record in json.loads(read(WINDOWS / "app/Assets" / path)):
            products = [p for p in (record["product"], record.get("otherProduct")) if p]
            assert len(set(products)) == len(products) and set(products) <= builds.keys()
            assert products or record["market"] == "Только Wi-Fi"
            assert re.fullmatch(r"A[0-9]{4}", record["model"])
            assert record["source"].startswith(("https://support.apple.com/", "https://www.apple.com/"))
            bands = [b for b in (1, 78, 79) if b in record["bands"]]
            variants.append([record["model"], products, record["name"], record["market"], bands, record["source"]])
    assert len({v[0] for v in variants}) == len(variants) == 232
    assert {p for v in variants for p in v[1]} == builds.keys()
    return [packed, list(pool), variants]


def build(path):
    assert __debug__ and path.suffix.lower() == ".html"
    data = json.dumps(collect(), ensure_ascii=False, separators=(",", ":")).replace("<", "\\u003c")
    html = (HERE / "template.html").read_text("utf-8")
    icon = base64.b64encode((WINDOWS / "app/Assets/Brand.png").read_bytes()).decode("ascii")
    css = (HERE / "style.css").read_text("utf-8").strip()
    js = (HERE / "app.js").read_text("utf-8").strip().replace("@DATA@", data)
    assert "</script" not in js and "</style" not in css
    for key, value in [("ICON", icon), ("VERSION", VERSION), ("CSS", css), ("JS", js), ("CSPJS", sha(js)), ("CSPCSS", sha(css))]:
        assert "@" + key + "@" in html
        html = html.replace("@" + key + "@", value)
    path.write_text(html, encoding="utf-8", newline="\n")
    print("PASS offline HTML with CSP", path.name, path.stat().st_size)


if __name__ == "__main__":
    build(Path(sys.argv[1]))
