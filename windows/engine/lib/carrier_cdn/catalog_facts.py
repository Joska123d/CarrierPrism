"""Short-lived read-only comparisons from authenticated Apple catalog scans.

Only aggregate, human-readable settings survive the scan, never installation
bytes. A preview is not a cache entry, a plan, or approval of a package.
"""
from collections import OrderedDict
from threading import Lock
import io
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


def encode_layer(settings):
    """Only transport canonical enums. This is not a precedence algorithm."""
    from profile_info import _FIELD_KEYS, nested
    fields=['-']*len(_FIELD_KEYS)
    for i in (0,1,2,5,7,8,9,10,11,12,13,17,19,20,21,23,24):
        value=nested(settings,*_FIELD_KEYS[i])
        if type(value) is bool:
            fields[i]='1' if value else '0'
    for i in (3,4):
        value=nested(settings,*_FIELD_KEYS[i])
        if i==4 and not value:
            value=nested(settings,'TechSettings','iRatPolicies','PreferredTechnologyInRoaming')
        if isinstance(value,str) and len(value)<=8:
            fields[i]={'wifi':'w','cellular':'c','ims':'i'}.get(value.casefold(),'-')
    label=settings.get('DataIndicatorOverrideForLTE')
    if label in ('LTE','4G'):
        fields[22]='l' if label=='LTE' else '4'
    return ''.join(fields)


def read_layers(image,data):
    """Optional read on the same authenticated IPSW, no additional image.

    The system default and RU/BY policies are separate, read-only observations.
    Never apply them to the operator plist or the package verification result.
    A full OTA supplies only complete, separately indexed layer data.
    """
    import stat
    from .download_retry import check_read,ReadStopped
    from carrier_semantics import _merge,_board_sources
    try:
        if data.get('source_type')=='ota':
            return (getattr(image,'system_policy',None)
                    if getattr(image,'_identity',None)==_target(data) else None)
        if not hasattr(image,'carrier_directory'):
            return None
        check_read(network=True)
        board=board_component(data['hardware'])
        # Keep the owning APFS objects alive while walking their entries.
        container,directory=image.carrier_directory()
        kind='iPad' if data['device'].startswith('iPad') else 'iPhone'
        layers=[]
        for name in ('Default.bundle','Russia.bundle','Belarus.bundle'):
            check_read(network=True)
            root=image.carrier_path if name=='Default.bundle' else '/System/Library/CountryBundles/'+kind
            folder=image._volume.get_file_entry_by_path(root+'/'+name)
            entry={}
            if folder is not None and stat.S_ISDIR(folder.get_file_mode()):
                count=folder.get_number_of_sub_file_entries()
                if not 0<=count<=2048:
                    return None
                for index in range(count):
                    if index%32==0:
                        check_read(network=True)
                    item=folder.get_sub_file_entry(index)
                    label=item.get_name()
                    if not isinstance(label,str) or not stat.S_ISREG(item.get_file_mode()):
                        continue
                    if label!='carrier.plist' and not _board_sources({label:0},board)[1]:
                        continue
                    if label in entry or len(entry)>=16:
                        return None
                    entry[label]=image._plist(item)
            value=entry.pop('carrier.plist',None)
            if value is not None:
                for key in sorted(entry):
                    value=_merge(value,entry[key])
                layers.append(encode_layer(value))
            else:
                layers.append('-'*31)
        return '|'.join(layers) if any(part.strip('-') for part in layers) else None
    except ReadStopped:
        raise
    except Exception:
        # Optional context never changes a complete verified catalogue into
        # an error and never supplies partial observations after a failed read.
        check_read()
        return None


class OTAContext:
    """Optional data observed in the first small-file stream of a full OTA.

    Never place Default or country bundles in the carrier index. Keep only the
    three encoded layers on the in-memory image. No additional archive parts,
    paths on disk, network URLs or privileges are needed. Incomplete context
    is discarded as a unit and is never used for installation or verification.
    """
    def __init__(self,hardware):
        self.board=board_component(hardware)
        self.wanted={}
        self.refs={}
        self.found={}
        self.invalid=False
        self.last=b''

    def prepare(self,raw,links,prefix):
        from .download_retry import ReadStopped, check_read
        from .ota_archive import bom_carriers
        from carrier_semantics import _board_sources
        country=prefix.replace(b'Carrier Bundles/',b'CountryBundles/')
        self.last=country+b'\xff'
        try:
            groups=[]
            for base,labels in ((prefix,('Default.bundle',)),(country,('Russia.bundle','Belarus.bundle'))):
                rows=bom_carriers(raw,base,context=labels)
                for name in labels:
                    names={p[len(name)+1:]:v for p,v in rows.items()
                           if p.startswith(name+'/') and isinstance(v,tuple)}
                    use=['carrier.plist',*_board_sources(names,self.board)[1]]
                    if len(use)>16:
                        raise ValueError('Excessive context')
                    group=[]
                    for child in use:
                        count,crc=names[child]
                        if not 0<count<=1<<20:
                            raise ValueError('Invalid context size')
                        key=base+(name+'/'+child).encode('ascii')
                        self.wanted[key]=(count,crc)
                        group.append(key)
                    groups.append(group)
            if sum(n for n,crc in self.wanted.values())>4<<20:
                raise ValueError('Oversize context')
            self.groups=groups
            # Only exact aliases between already inventoried context files.
            src=None
            for i,line in enumerate(io.BytesIO(links)):
                if i%1024==0:
                    check_read(network=True)
                name=line[1:].rstrip(b'\r\n')
                if line.startswith(b'='):
                    src=name
                elif line.startswith(b'+') and name in self.wanted:
                    if name in self.refs or self.wanted.get(src)!=self.wanted[name]:
                        raise ValueError('Ambiguous context')
                    self.refs[name]=src
            if set(self.refs.values())&self.refs.keys():
                raise ValueError('Indirect context')
        except ReadStopped:
            raise
        except Exception:
            self.invalid=True

    def take(self,name,kind,buf):
        if self.invalid or name not in self.wanted:
            return
        from .ota_archive import cksum
        if (kind!=70 or name in self.found or name in self.refs
                or self.wanted[name]!=(len(buf),cksum(buf))):
            self.invalid=True
        else:
            self.found[name]=buf

    def tail(self,stream,entry=None):
        """Bound the optional read after the ordinary scan has completed."""
        from .ota_archive import _entry
        from .download_retry import ReadStopped, check_read
        try:
            limit=4<<20
            for i in range(12000):
                if self.invalid or len(self.found)+len(self.refs)>=len(self.wanted):
                    return
                if i%128==0:
                    check_read(network=True)
                record=entry if i==0 and entry is not None else _entry(stream)
                if not record or record[0]>self.last:
                    return
                name,kind,count,_=record
                limit-=count
                if limit<0:
                    return
                self.take(name,kind,stream.take(count))
        except ReadStopped:
            raise
        except Exception:
            self.invalid=True

    def policy(self):
        if self.invalid or not self.wanted or len(self.found)+len(self.refs)!=len(self.wanted):
            return None
        from .util import plist_mapping
        from .download_retry import ReadStopped
        from carrier_semantics import _merge
        try:
            layers=[]
            for group in self.groups:
                settings={}
                for name in group:
                    data=self.found[self.refs.get(name,name)]
                    mapping=plist_mapping(data,1<<20,'Invalid system layer')
                    settings=_merge(settings,mapping)
                layers.append(encode_layer(settings))
            return '|'.join(layers) if any(part.strip('-') for part in layers) else None
        except ReadStopped:
            raise
        except Exception:
            return None


def context(row):
    """Reuse a live scan on a saved file of the identical device and build."""
    if not isinstance(row.get('cdn'),dict):
        return None
    try:
        key=_target(row['cdn'])
        with _lock:
            if key not in _views:
                return None
        preview=get(row)
        return preview[2].get('systemBasis') if preview else None
    except (KeyError,ValueError,TypeError):
        return None
