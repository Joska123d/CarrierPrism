"""Short-lived read-only comparisons from authenticated Apple catalog scans.

Only aggregate, human-readable settings survive the scan, never installation
bytes. A preview is not a cache entry, a plan, or approval of a package.
"""
from collections import OrderedDict
import plistlib
from .util import board_component

# Newer models and new OS versions need no hand-maintained example.
# Retain a bounded set in this worker. Disk metadata never supplies values.
_views = OrderedDict()


def _target(row):
    return row['device'],row['build'],board_component(row['hardware'])


def summarize(files,board):
    """Use exactly the same board merge and labels as downloaded files."""
    import carrier_app
    from profile_info import describe
    settings=plistlib.loads(files['carrier.plist'])
    if not isinstance(settings,dict):
        return None
    hw=board_component(board)
    for name in sorted(files):
        if not (name.startswith('overrides_') and name.endswith('.plist')) or '/' in name:
            continue
        if hw not in name[10:-6].casefold().split('_'):
            continue
        settings=carrier_app._merge(settings,plistlib.loads(files[name]))
        break
    if not isinstance(settings,dict):
        return None
    value=settings.get('GlobalMVNO')
    return tuple((str(k),str(v)) for k,v in describe(settings)),value if type(value) is bool else None


def collect(group,name,meta,files,board,proof):
    try:
        values=summarize(files,board)
        if values:
            group[name]=(meta['identifier'],meta['version'],proof,values)
    except (ValueError,TypeError,KeyError,AttributeError,RecursionError,OverflowError,
            plistlib.InvalidFileException,IndexError):
        # A missing optional description must neither grant eligibility
        # nor invalidate an otherwise verified signature.
        return


def publish(data,group):
    key=_target(data)
    _views.pop(key,None)
    if group:
        _views[key]=group
        while len(_views)>4:
            _views.popitem(last=False)


def get(row):
    cdn=row.get('cdn')
    if not isinstance(cdn,dict):
        return None
    try:
        from .origin import expected
        target=_target(cdn)
        name=cdn['bundle']
        found=_views.get(target,{}).get(name)
        if (found and found[:2]==(row.get('identifier'),row.get('version')) and
                found[2]==expected(*target,name)):
            return found[3]
    except (KeyError,TypeError,ValueError):
        pass
    return None
