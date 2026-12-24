"""Short-lived read-only comparisons from authenticated Apple catalog scans.

Only aggregate, human-readable settings survive the scan, never installation
bytes. A preview is not a cache entry, a plan, or approval of a package.
"""
from collections import OrderedDict
from threading import Lock
import plistlib
from .util import board_component

# Newer models and new OS versions need no hand-maintained example.
# Retain a bounded set in this worker. Disk metadata never supplies values.
_views = OrderedDict()
_lock = Lock()


def _target(row):
    return row['device'],row['build'],board_component(row['hardware'])


def summarize(files,board):
    """Use exactly the same board merge and labels as downloaded files."""
    from carrier_semantics import board_parameters
    return _summary(board_parameters(files,board_component(board)))


def _summary(settings):
    from profile_info import describe
    value=settings.get('GlobalMVNO')
    return tuple((str(k),str(v)) for k,v in describe(settings)),value if type(value) is bool else None


def collect(group,name,meta,files,board,proof,device=""):
    from profile_info import profile_details
    try:
        settings,evidence=profile_details(files,board_component(board),device)
        group[name]=(meta['identifier'],meta['version'],proof,(*_summary(settings),evidence))
    except (ValueError,TypeError,KeyError,AttributeError,RecursionError,OverflowError,
            plistlib.InvalidFileException,IndexError):
        # A missing optional description must neither grant eligibility
        # nor invalidate an otherwise verified signature.
        return


def _copy_facts(facts):
    # The 31 labels live in an immutable tuple. Only structured annotations
    # need copying, including the optional array of EVS parameter sets.
    labels,flag,details=facts
    evidence=details.copy()
    if 'voiceModes' in evidence:
        evidence['voiceModes']=[mode.copy() for mode in evidence['voiceModes']]
    return labels,flag,evidence


def publish(data,group):
    key=_target(data)
    entries={k:(ident,v,proof,_copy_facts(facts)) for k,(ident,v,proof,facts) in group.items()}
    with _lock:
        _views.pop(key,None)
        if entries:
            _views[key]=entries
            while len(_views)>4:
                _views.popitem(last=False)


def available(data):
    """Only for skipping an optional network request. Never proves suitability."""
    with _lock:
        return bool(_views.get(_target(data)))


def get(row):
    cdn=row.get('cdn')
    if not isinstance(cdn,dict):
        return None
    try:
        from .origin import expected,_profile_location
        device,build,board,name,_=_profile_location(row)
        target=device,build,board
        with _lock:
            found=_views.get(target,{}).get(name)
        if (found and found[:2]==(row.get('identifier'),row.get('version')) and
                found[2]==expected(*target,name)):
            with _lock:
                if _views.get(target,{}).get(name) is not found:
                    return None
                _views.move_to_end(target)
            return _copy_facts(found[3])
    except (KeyError,TypeError,ValueError):
        pass
    return None
