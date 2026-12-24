"""Build the portable, offline compatibility viewer from CarrierPrism assets.

With CPython 3.11+ run python -B docs/portable/catalog/build.py <output.html>.
Only the Python standard library is needed. No personal data or network access.
"""
from pathlib import Path
import base64
import hashlib
import json
import re
import sys
import zipfile

HERE = Path(__file__).parent.resolve()
WINDOWS = HERE.parents[2] / "windows"
VERSION = "8.10.0"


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
    with zipfile.ZipFile(WINDOWS / "engine/AppleCatalogs.zip") as bundle:
        sources = json.loads(bundle.read("sources.json"))
        counts = {k: bundle.getinfo("targets/" + k + ".bin").file_size // 6 for k in sources}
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
            items.append([pool.setdefault(item, len(pool)), source])
        assert len({r["build"] for r in records}) == len(records)
        assert any(b["channel"] == "stable" for b in records)
        packed.append([product, board, name, product in nr, items])
    assert len(used) == len(sources) == 627, (len(used), sorted(set(sources) - used)[:6])
    assert sum(map(len, builds.values())) == 7571 and sum(counts.values()) == 310700
    print("PASS 65 models, 7571 build entries,", len(pool), "build labels, 627 reference sets")
    return [packed, list(pool)]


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
