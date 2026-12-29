"""Human-readable OS names for messages only. Never used to select or verify a file."""
import json
from functools import lru_cache
from pathlib import Path
import re
import sys
import zipfile


_TITLE = re.compile(
    r"(?P<number>[1-9][0-9]{0,2}(?:\.[0-9]{1,3}){1,3})"
    r"(?: (?P<name>beta|rc|release candidate)(?: (?P<seed>[1-9][0-9]{0,2}(?:\.[0-9]{1,3})?))?)?",
    re.I | re.ASCII,
)


def device_title(label):
    """The same grammar for source hints, single-build cards and UI labels."""
    if not isinstance(label,str) or len(label)>90 or not (match:=_TITLE.fullmatch(label)):
        return None
    return match if int(match["number"].partition(".")[0])>=18 else None


def release_title(label,channel):
    # The version in an external catalog may spell out Release Candidate.
    # Emit one public form for the menu, status, and portable diagnostics.
    if not (match:=device_title(label)):
        return None
    version=match["number"]
    if channel not in ("beta","rc","local","public","release","stable"):
        return None
    if not match["name"]:
        return version,version
    actual="beta" if match["name"].lower()=="beta" else "rc"
    if actual!=channel:
        return None
    seed=" "+match["seed"] if match["seed"] else ""
    return version,version+(" beta" if actual=="beta" else " RC")+seed


def _entry(row):
    channel=row.get("channel")
    raw=row.get("label")
    if not isinstance(raw,str):
        return None
    parsed=release_title(raw.removesuffix(' · OTA'),channel)
    if not parsed or parsed[0]!=row.get("version"):
        return None
    version,label=parsed
    if channel=='beta':
        if label==version+' beta':
            label=version+' beta 1'
        elif label==version:
            label+=' beta'
    elif channel=='rc' and label==version:
        label+=' RC'
    return version,label


@lru_cache(maxsize=1)
def _menus():
    # The same public offline menu as the picker, packaged in the worker.
    try:
        if hasattr(sys,'_MEIPASS'):
            with zipfile.ZipFile(Path(sys._MEIPASS)/'Adapter.zip') as archive:
                data=archive.read('Builds.json')
        else:
            data=(Path(__file__).resolve().parents[3]/'app/Assets/Builds.json').read_bytes()
        return {(product,row['build']):entry for product,rows in json.loads(data).items()
                for row in rows if (entry:=_entry(row))}
    except (OSError,ValueError,TypeError,KeyError,AttributeError,zipfile.BadZipFile):
        return {}


# Per-process public directory metadata only. Local cache entries without
# channel information cannot overwrite a more complete name.
_live={}


def remember(product,rows):
    for row in rows:
        if row.get('channel')!='local' and (entry:=_entry(row)):
            _live[product,row['build']]=entry


def os_title(product,build,version=''):
    name='iPadOS' if str(product).startswith('iPad') else 'iOS'
    key=(product,build)
    known=_live.get(key) or _menus().get(key)
    if not re.fullmatch(r'[0-9]+(?:\.[0-9]+){1,3}',str(version)):
        version=''
    label=known[1] if known and (not version or version==known[0]) else version
    return f"{name} {label or '· версия неизвестна'} ({build})"
