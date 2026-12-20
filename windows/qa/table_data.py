"""Independent check of the actual self-contained, published comparison."""
import base64, hashlib, json, re, sys
from pathlib import Path
from urllib.parse import urlsplit

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "app/Assets"


def check(path):
    html = path.read_text("utf-8")
    assert html.count("<script") == 2 and html.count("<style>") == 1
    assert "connect-src 'none'" in html and "default-src 'none'" in html
    assert not re.search(r"<(?:script|link|img|iframe|object)\b[^>]*\b(?:src|href)\s*=", html, re.I)
    for tag in ("style", "script"):
        payload = html.split("<" + tag + ">")[1].split("</" + tag + ">")[0]
        fingerprint = base64.b64encode(hashlib.sha256(payload.encode()).digest()).decode()
        assert tag + "-src 'sha256-" + fingerprint + "'" in html, tag
    data = json.loads(html.split(' id="records">')[1].split("</script>")[0])
    sources = json.loads((ASSETS / "ProfileGuide.json").read_bytes())
    original = json.loads((ASSETS / "GuideExamples.json").read_bytes())
    samples = [*original["snapshots"]]
    samples.extend(json.loads(f.read_bytes()) for f in (ASSETS / "Guides").glob("*.json"))
    cases = {(f["target"]["product"], f["target"]["build"]): f for f in samples
             if f["target"]["product"].startswith("iPhone")}
    assert len(cases) == len(data["s"]) == 14
    assert sorted(data["order"]) == list(range(31)) and data["fields"] == original["fields"]
    assert len(data["ops"]) == 13 and data["ops"] == [o for o in sources["entries"] if o["id"] != "other"]
    logo_names = {op['id'] for op in data["ops"]}
    assert set(data["logos"]) == logo_names
    for name in sorted(logo_names):
        assert base64.b64decode(data["logos"][name].split(",")[1], validate=True) == next((ASSETS / "Operators").glob(name + ".*")).read_bytes()
    assert data["sources"].keys() == {r for o in data["ops"] for r in o["refs"]}
    for key, entry in data["sources"].items():
        link = urlsplit(entry["url"])
        assert entry == sources["sources"][key] and link.scheme == "https" and link.hostname
        assert not link.username and not link.password
    print("PASS CSP and offline assets, 13 operators,", len(data["sources"]), "source links")
    allowed = {key.split("@")[0] for op in data["ops"]
               for key in [op["native"], *[v["key"] for v in op["choices"]]] if key}
    records = 0
    for item in data["s"]:
        ident = (item["target"]["product"], item["target"]["build"])
        expected = cases.pop(ident)
        assert item["target"] == expected["target"] and item["title"] == expected["title"]
        exact = [f for f in expected["files"] if f["name"] in allowed]
        assert item["files"] == exact and len(exact) >= 10, ident
        assert len({(f["name"], f["version"], f["bundled"]) for f in exact}) == len(exact)
        for f in exact:
            assert len(f["values"]) == 31 and all(isinstance(s, str) for s in f["values"])
        records += len(exact)
    assert not cases
    print("PASS 14 catalogs,", records, "files,", 31*records, "cells identical to application")


if __name__ == "__main__":
    check(Path(sys.argv[1]))
