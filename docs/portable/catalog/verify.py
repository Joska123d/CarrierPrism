"""Verify the shipped offline page against the complete per-board source inventory."""
from collections import Counter
import hashlib
import json
from pathlib import Path
import re
import struct
import tempfile
import zipfile

from build import build, reference_counts, sha, WINDOWS, VERSION


def tiny(path, raw, extra=False, pin_ok=True):
    archive, pin = path / 'test.zip', path / 'pin.txt'
    with zipfile.ZipFile(archive, 'w') as f:
        f.writestr('sources.json', '{"sample":"sample"}')
        f.writestr('hashes.bin', b'x' * 32)
        f.writestr('names.json', '["sample.bundle"]')
        f.writestr('targets/sample.bin', raw)
        if extra:
            f.writestr('unexpected', b'')
    expected = hashlib.sha256(archive.read_bytes()).hexdigest() if pin_ok else '0' * 64
    pin.write_text(f'SHA256 = "{expected}"\n', encoding='utf-8')
    return reference_counts(archive, pin)


def check():
    if not __debug__:
        raise RuntimeError("Run these checks without -O")
    with tempfile.TemporaryDirectory() as name:
        d = Path(name)
        out = d / "Compatibility.html"
        build(out)
        raw = out.read_bytes()
        build(out)
        assert raw == out.read_bytes() and b"\r" not in raw
        html = raw.decode()
        assert "CarrierPrism " + VERSION in html and "4PDA" in html
        assert "@" + "DATA@" not in html and "default-src 'none'" in html
        for tag in ('style', 'script'):
            (code,) = re.findall(r'<'+tag+r'>(.*?)</'+tag+r'>', html, re.S)
            assert html.count(f"{tag}-src 'sha256-{sha(code)}'") == 1
        good = struct.pack(">HI", 0, 0)
        assert tiny(d, good) == ({"sample": 1}, 1)
        for args in [(b"",), (good + good,), (good[:-1],), (struct.pack(">HI", 1, 0),),
                     (struct.pack(">HI", 0, 1),), (good, True), (good, False, False)]:
            try:
                tiny(d, *args)
            except ValueError:
                continue
            raise AssertionError("Corrupt reference accepted")

    payload = html.split('const [models, builds, variants] = ', 1)[1]
    models, builds, variants = json.JSONDecoder().raw_decode(payload)[0]
    lookup = {code:rest for code,*rest in variants}
    assert len(lookup) == len(variants) == 232
    for path in ("RadioVariants.json", "TabletVariants.json"):
        for row in json.loads((WINDOWS / "app/Assets" / path).read_bytes()):
            entries = list(filter(None, (row["product"],row.get("otherProduct"))))
            bands = sorted({1,78,79}.intersection(row["bands"]))
            assert lookup.pop(row["model"]) == [entries,row["name"],row["market"],bands,row["source"]]
    assert not lookup
    asset = json.loads((WINDOWS / "app/Assets/Builds.json").read_bytes())
    totals = Counter()
    revisions = Counter()
    partial = []
    with zipfile.ZipFile(WINDOWS / 'engine/AppleCatalogs.zip') as archive:
        sources = json.loads(archive.read('sources.json'))
        assert {k[0] for k in models} == set(asset)
        for product, board, name, nr, items in models:
            rows = {r["build"]:r for r in asset[product]}
            stable = []
            seen = set()
            for idx, count, limited in items:
                title, version, build_id, channel, date, is_ota = builds[idx]
                b = rows[build_id]
                assert version == b["version"] and channel == b["channel"]
                assert date == (b.get("released") or "") and title.startswith(version)
                if channel == "stable":
                    stable.append(tuple(map(int,version.split("."))))
                assert build_id not in seen
                seen.add(build_id)
                key = f"{product}_{board[:-2].lower()}_{build_id}"
                if key in sources:
                    assert count * 6 == len(archive.read(f"targets/{key}.bin"))
                    assert bool(is_ota) == sources[key].endswith(".zip")
                    totals["catalogs"] += 1
                    totals["rows"] += count
                    totals["ota"] += is_ota
                else:
                    assert not count and not limited
                if limited:
                    partial.append((product,title,build_id,count))
                if build_id in ("24D5036l","24D5036h"):
                    assert title == "27.4 beta 1" and count
                    revisions[build_id] += 1
                    if product == "iPhone18,4":
                        assert count == 680
                totals["builds"] += 1
            assert seen == rows.keys() and stable and stable == sorted(stable,reverse=True)
    assert revisions == {"24D5036h":57, "24D5036l":57}
    assert partial == [("iPad13,2","18.2 beta 2","22C5125e",304)]
    assert totals == {"builds":7571, "catalogs":751, "rows":372920, "ota":43}
    print("PASS", VERSION, dict(totals), dict(revisions), partial, "CSP, deterministic, 7 damaged inputs rejected")


if __name__ == "__main__":
    check()
