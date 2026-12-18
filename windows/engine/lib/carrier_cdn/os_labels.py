"""Human-readable OS names for messages only. Never used to select or verify a file."""
import json
from functools import lru_cache
from pathlib import Path
import re
import sys
import zipfile


def _entry(row):
    version=str(row.get('version',''))
    label=str(row.get('label','')).removesuffix(' · OTA')
    if not re.fullmatch(r'[0-9]+(?:\.[0-9]+){1,3}',version):
        return None
    # Limit diagnostic text to the OS number and the published release channel.
    if not re.fullmatch(re.escape(version)+r'(?: (?:beta|RC)(?: [0-9]+(?:\.[0-9]+)*)?)?',label,re.I):
        return None
    if row.get('channel')=='beta':
        if label.lower()==version+' beta':
            label=version+' beta 1'
        elif label==version:
            label+=' beta'
    elif row.get('channel')=='rc' and label==version:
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
