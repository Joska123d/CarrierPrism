"""Build the stand-alone HTML in a new path. No network, compression or server
is needed to open it. Only the build may need the .NET SDK restore sources.
"""
from pathlib import Path
import base64
import hashlib
import json
import re
import sys
import shutil
import subprocess
import tempfile

root=Path(__file__).resolve().parent
def read(n):
    return (root/n).read_text(encoding="utf-8-sig").strip()
def encoded(b):
    return base64.b64encode(b).decode("ascii")
def digest(t):
    return encoded(hashlib.sha256(t.encode()).digest())
def render(index):
    payload=index.read_text(encoding="utf8")
    snapshot=json.loads(payload)
    if snapshot.get("edition")!="8.14.1" or not snapshot.get("total"):
        raise ValueError("Wrong set")
    # Keep data as inert, escaped JSON. All labels are inserted as text nodes.
    payload=payload.replace("&",r"\u0026").replace("<",r"\u003c").replace(">",r"\u003e")
    css=read("guide.css")
    js=read("guide-index.js")+"\n"+read("guide.js")
    if re.search(r"</script|\.innerHTML|document\.write|\.outerHTML|XMLHttpRequest|\bfetch\s*\(|\beval\s*\(",js,re.I):
        raise ValueError("Unsafe rendering or network dependency")
    if re.search(r"</style|url\s*\(|@import",css,re.I):
        raise ValueError("Unexpected stylesheet dependency")
    slots=dict(HASH=digest(js),STYLEHASH=digest(css),CSS=css,JS=js,JSON=payload,
               BRAND=encoded((root.parent/"app/Assets/Brand.png").read_bytes()))
    template=read("page.html")
    used=re.findall(r"@@([A-Z]+)@@",template)
    if set(used)!=set(slots) or len(used)!=len(slots)+1:raise ValueError("Missing or repeated slot")
    return re.sub(r"@@([A-Z]+)@@",lambda m:slots[m[1]],template)+"\n"
def main(destination):
    out=Path(destination).resolve()
    if out.exists() or out.suffix.lower()!=".html":raise ValueError("Choose a new .html file")
    with tempfile.TemporaryDirectory(prefix="CrossBrowser-") as work:
        index=Path(work)/"archive.json"
        subprocess.run(["dotnet","run","--project","browser/Export.csproj","-c","Release","--",index],
                       cwd=root.parent,check=True)
        page=render(index).encode("utf-8")
        if shutil.which("node"):
            test=Path(work)/"test.html"
            test.write_bytes(page)
            subprocess.run(["node",root/"test.cjs",test],cwd=root.parent,check=True)
    with out.open("xb")as f:f.write(page)
    print(out.name,len(page),"SHA256",hashlib.sha256(page).hexdigest())
if __name__=="__main__":
    if len(sys.argv)!=2:raise SystemExit("Pass one new path ending in .html")
    main(sys.argv[1])
