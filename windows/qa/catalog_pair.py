"""Prepare the two real iPadOS 18 catalogs for the actualhistory WPF test.

Run with --online in a test workspace. Fetches the indexed metadata from
Apple, verifies the identity and file list of both catalogs, writes no packages.
With no options the test reads only the two previously prepared indexes.
"""
import argparse
import json

from resurvey import ROOT, roster, origin, firmware_download, snapshot
from carrier_cdn.index import validate_index
from carrier_cdn.util import atomic_write_json
from cs_releases import compare


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--online",action="store_true")
    args=parser.parse_args()
    root=ROOT/"tmp/history-pair/Data/cdn/indexes"
    records=dict(roster())
    pair=[]
    for build in ("22A5282m","22A5297f"):
        url,device,hw,code,version=records[f"iPad13,2_j308_{build}"]
        path=root/f"{device}_{code}_{hw}.json"
        if not path.exists() and args.online:
            with firmware_download(lambda:False,lambda msg:None), \
                    origin.apple_image(url,device,hw.upper()+"AP",code,version,repeat=True) as (image,_):
                data=image.index()
        else:
            data=json.loads(path.read_bytes())
        validate_index(data)
        if (data["device"],data["hardware"],data["build"],data["ios"],data["source_url"])!=(device,hw,code,version,url):
            raise ValueError("Wrong firmware for "+code)
        if set(data["profiles"])!=set(snapshot.catalog(device,code,hw)):
            raise ValueError("Unexpected directory for "+code)
        if not path.exists():
            root.mkdir(parents=True,exist_ok=True)
            atomic_write_json(path,data)
        pair.append(data)
    diff=compare(*pair)
    assert (diff["previous"],diff["total"],diff["filesCompared"],diff["filesUnknown"])==(300,303,278,0)
    assert [row["name"] for row in diff["items"] if row["state"]=="files"]==["Dialog_lk","Softbank_jp"]
    print("PASS 300 / 303, 2 of 278 matched versions with distinct files. Ready for actualhistory.")


if __name__=="__main__":
    main()
