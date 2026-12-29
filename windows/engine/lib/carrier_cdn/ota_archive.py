"""Read the selected carrier subtree of a *full*, public OTA payload.

Supports only the bounded BOMStore v1 / PBZX / YAA1 forms checked below.
Never mounts the filesystem, executes an updater, follows on-disk links or
applies a delta. POSIX cksum matches the BOM inventory, not an authenticity
test. BundleCache additionally verifies the original Apple signatures.
"""
import binascii
import io
import lzma
import re
import struct
import zipfile
from .download_retry import check_read
from .errors import IntegrityError
from .util import require

BASE = b"System/Library/Carrier Bundles/iPhone/"
PAD_BASE = b"System/Library/Carrier Bundles/iPad/"
SKIP = frozenset({"Default.bundle", "DefaultBCAM.bundle", "OtherKnown.bundle"})
MiB = 1 << 20
_COMPONENT = re.compile(rb"[A-Za-z0-9_+.-]{1,170}")
_CARRIER = re.compile(rb"[A-Za-z0-9_+.-]{1,160}\.bundle")


def _safe(value):
    return bool(_COMPONENT.fullmatch(value) and value not in (b".", b"..")
                and not value.endswith(b"."))


def _block(data, offset, length):
    require(0 <= offset <= len(data) and 0 <= length <= len(data) - offset,
            "OTA table outside file")
    return data[offset:offset+length]


def bom_carriers(data,prefix=BASE,*,context=None):
    """Walk the Paths B-tree, retaining only direct parents in this subtree."""
    require(32 <= len(data) <= 64 * MiB and data[:8] == b"BOMStore", "Invalid OTA BOM")
    version, count, base, size, labels, namesize = struct.unpack_from(">6I", data, 8)
    require(version == 1 and 1 <= count <= 2_500_000 and 4 <= size <= len(data)-base,
            "Unsupported OTA BOM version")
    table_count, = struct.unpack_from(">I", data, base)
    require(0 < table_count <= 2_500_001 and table_count*8+4 <= size, "Invalid OTA BOM table")

    def get(i):
        if not 0 < i < table_count:
            raise IntegrityError("Bad OTA block reference")
        start, length = struct.unpack_from(">II", data, base+4+i*8)
        return _block(data, start, length)

    require(4 <= namesize <= 16384, "Invalid OTA names")
    keys = _block(data, labels, namesize)
    n, = struct.unpack_from(">I", keys)
    require(n <= 128, "Large OTA name table")
    at, tree = 4, None
    for _ in range(n):
        require(at+5<=len(keys), "Incomplete OTA name record")
        k, length = struct.unpack_from(">IB", keys, at)
        name = _block(keys, at+5, length).rstrip(b"\0")
        if name == b"Paths":
            require(tree is None, "Duplicate OTA Paths")
            tree = get(k)
        at += 5+length
    require(tree and len(tree) >= 20 and tree[:4] == b"tree", "Missing OTA Paths")
    version, pointer, node_size, total = struct.unpack_from(">4I", tree, 4)
    require(version == 1 and 1 <= total <= 780_000 and 12 <= node_size <= 65536,
            "Unsupported OTA path table")
    parents, visited, rows = {0:b""}, set(), {}
    destinations = set()
    root = b"./"+prefix
    num = last = 0
    leaf_level = False
    while pointer:
        check_read(network=True)
        require(pointer not in visited and len(visited)<12000, "Invalid OTA tree link")
        visited.add(pointer)
        leaf = get(pointer)
        require(len(leaf)>=12, "Incomplete OTA tree node")
        branch, entries, nxt, _ = struct.unpack_from(">HHII", leaf)
        require(branch in (0,1) and 1 <= entries and 12+entries*8 <= len(leaf) <= node_size,
                "Invalid OTA tree node")
        if not branch:
            require(not leaf_level and len(visited)<=16, "Invalid OTA tree depth")
            pointer, = struct.unpack_from(">I", leaf, 12)
            continue
        leaf_level = True
        num += entries
        require(num<=total, "Unexpected OTA path count")
        for key, val in struct.iter_unpack(">II", leaf[12:12+entries*8]):
            # Ignore all other folders without decoding filenames or file contents.
            raw = get(val)
            require(len(raw)>=4, "Missing OTA parent")
            parent, = struct.unpack_from(">I", raw)
            if parent<last:
                raise IntegrityError("Disordered OTA parent index")
            last=parent
            if parent not in parents:
                continue
            require(5 <= len(raw) <= 2048 and not raw[-1], "Invalid OTA name")
            name=raw[4:-1]
            path=parents[parent]+b"/"+name if parent else name
            if not (root.startswith(path+b"/") or path.startswith(root)):
                continue
            entry=get(key)
            require(len(entry)==8, "Invalid OTA file reference")
            item, reference = struct.unpack(">II", entry)
            meta=get(reference)
            require(item and len(meta)>=27 and meta[0] in (1,2,3), "Unsupported OTA file")
            if meta[0]==2:
                require(item not in parents and len(parents)<12000, "Duplicate OTA parent")
                parents[item]=path
            if not path.startswith(root):
                continue
            sub=path[len(root):]
            parts=sub.split(b"/")
            bundle=parts[0].decode("ascii","replace")
            if parts[0].startswith(b"._") or (bundle in SKIP if context is None else bundle not in context):
                continue
            require(b"/" not in name and len(parts)<=16 and all(_safe(p) for p in parts), "Unsafe OTA path")
            sub=sub.decode("ascii")
            folded=sub.casefold()
            require(folded not in destinations and len(rows)<30000, "Duplicate or excessive OTA entries")
            destinations.add(folded)
            if meta[0]==3:
                require(len(meta)>=31, "Incomplete OTA alias")
                size, = struct.unpack_from(">I", meta, 27)
                require(len(parts)==1 and 1<size<=240, "Unsupported OTA alias")
                target=_block(meta,31,size)
                require(target.endswith(b"\0") and _safe(target[:-1]), "Invalid OTA alias")
                rows[sub]=target[:-1].decode("ascii")
            else:
                require(_CARRIER.fullmatch(parts[0]), "Not a carrier directory")
                if meta[0]==1:
                    length, = struct.unpack_from(">I",meta,18)
                    check, = struct.unpack_from(">I",meta,23)
                    require(len(parts)>=2 and length<=8*MiB, "Invalid OTA bundle file")
                    rows[sub]=(length,check)
                else:
                    rows[sub]=None
        pointer=nxt
    require(num==total and rows, "Incomplete OTA path table")
    return rows


_REFLECT=bytes(int(f"{n:08b}"[::-1],2) for n in range(256))
_CHUNK=256<<10


def cksum(data):
    """POSIX cksum over the file followed by the shortest little-endian size.

    crc32 uses reflected bytes and inverts the register on entry/exit.
    Start at an all-zero internal register and reflect the final 32 bits.
    """
    size=len(data)
    crc=0xffffffff
    for offset in range(0,size,_CHUNK):
        check_read(network=True)
        crc=binascii.crc32(data[offset:offset+_CHUNK].translate(_REFLECT),crc)
    tail=size.to_bytes((size.bit_length()+7)//8,"little")
    crc=binascii.crc32(tail.translate(_REFLECT),crc)
    return int.from_bytes(crc.to_bytes(4,"little").translate(_REFLECT),"big")


def _zipitem(archive,name,limit):
    part=archive.getinfo(name)
    require(0<part.file_size<=limit and 0<part.compress_size<=limit
            and not part.flag_bits & 1 and part.compress_type in (zipfile.ZIP_STORED,zipfile.ZIP_DEFLATED),
            "Unsupported OTA ZIP member")
    return part


def member(archive,name,limit):
    part=_zipitem(archive,name,limit)
    remaining=part.file_size
    with archive.open(part) as stream:
        with io.BytesIO() as data:
            while True:
                check_read(network=True)
                chunk=stream.read(min(remaining+1,2*MiB))
                if not chunk:
                    require(not remaining,"Incomplete OTA ZIP member")
                    return data.getvalue()
                require(len(chunk)<=remaining,"Excessive OTA ZIP member")
                data.write(chunk)
                remaining-=len(chunk)


def hardlinks(data,rows,prefix=BASE):
    """Map aliases to the exact source inside the same verified subtree."""
    source=None
    copies={}
    check_read(network=True)
    # Keep every change of source, including resets outside our subtree.
    # Avoid a list of millions of strings for a large sparse inventory.
    records=rb"(?:\A|[\r\n])(=[^\r\n]*|\+"+re.escape(prefix)+rb"[^\r\n]*)"
    for i,match in enumerate(re.finditer(records,data)):
        if i%1024==0:
            check_read(network=True)
        line=match[1]
        if line.startswith(b"="):
            source=line[1+len(prefix):].decode("ascii") if line.startswith(b"="+prefix) else None
        elif line.startswith(b"+"+prefix):
            name=line[1+len(prefix):].decode("ascii")
            if name in rows:
                require(source in rows and name!=source and isinstance(rows[name],tuple)
                        and rows[source]==rows[name] and name not in copies,
                        "Invalid OTA hardlink")
                copies[name]=source
    check_read(network=True)
    return copies


def _bytes(stream,n):
    # A PBZX block can be larger than one allowed HTTP range. Bound
    # each request without changing the existing payload and transfer limits.
    require(0<=n<=8*MiB, "Invalid OTA block size")
    # Avoid retaining one Python object per fragment on short network reads.
    parts=None
    while n:
        check_read(network=True)
        requested=min(n,2*MiB)
        value=stream.read(requested)
        require(0<len(value)<=requested,"Short OTA payload")
        if parts is None:
            if len(value)==n:
                return value
            parts=io.BytesIO()
        parts.write(value)
        n-=len(value)
    return parts.getvalue() if parts is not None else b""


def _pbzx(src):
    # A full OTA is many GB. Only decode the prefix containing carrier
    # entries in the small-file streams. HTTP range limits still apply.
    magic, nominal = struct.unpack(">4sQ",_bytes(src,12))
    require(magic==b"pbzx" and 1<=nominal<=8*MiB, "Unsupported OTA compression")
    for _ in range(24):
        check_read(network=True)
        first=src.read(1)
        if not first:
            return
        require(len(first)==1, "Invalid OTA stream read")
        expected,packed=struct.unpack(">QQ",first+_bytes(src,15))
        require(0<packed<=expected<=nominal, "Invalid PBZX sizes")
        data=_bytes(src,packed)
        check_read(network=True)
        if packed!=expected:
            try:
                dec=lzma.LZMADecompressor(format=lzma.FORMAT_XZ,memlimit=64*MiB)
                data=dec.decompress(data,max_length=expected+1)
            except lzma.LZMAError as exc:
                raise IntegrityError("Corrupt OTA compression") from exc
            require(dec.eof and not dec.unused_data and len(data)==expected,"Corrupt OTA PBZX block")
        yield data
    # Exactly 24 complete blocks may be followed by EOF, never a 25th block.
    require(not src.read(1), "OTA stream exceeds the selective reader limit")


class _Payload:
    def __init__(self, chunks):
        self.current=io.BytesIO()
        self.chunks=iter(chunks)

    def take(self,size,optional=False):
        result=self.current.read(size)
        if len(result)==size:
            return result
        parts=[result]
        needed=size-len(result)
        while needed:
            block=next(self.chunks,None)
            if block is None:
                if optional and needed==size:
                    return b""
                raise IntegrityError("Short Apple Archive record")
            self.current=io.BytesIO(block)
            part=self.current.read(needed)
            parts.append(part)
            needed-=len(part)
        return b"".join(parts)


_FIELDS={b"1":1,b"2":2,b"4":4,b"8":8,b"A":2,b"B":4,b"C":8,b"S":8,b"T":12}


def _entry(inp):
    lead=inp.take(6,optional=True)
    if not lead:
        return None
    magic,n=struct.unpack("<4sH",lead)
    require(magic==b"YAA1" and 17<=n<=8192, "Unsupported Apple Archive header")
    info=inp.take(n-6)
    require(info[:4]==b"TYP1" and info[5:9]==b"PATP" and info[4:5] in (b"D",b"L",b"F"),
            "Unsupported Apple Archive entry")
    length,=struct.unpack_from("<H",info,9)
    name=_block(info,11,length)
    i=11+length
    size=None
    target=None
    known=set()
    while i<len(info):
        require(i+4<=len(info),"Short OTA field")
        key=info[i:i+3]
        kind=info[i+3:i+4]
        i+=4
        require(key not in known, "Repeated OTA archive field")
        known.add(key)
        if key==b"LNK" and kind==b"P":
            require(info[4:5]==b"L" and i+2<=len(info),"Invalid OTA link field")
            count,=struct.unpack_from("<H",info,i)
            target=_block(info,i+2,count)
            i+=2+count
            continue
        count=_FIELDS.get(kind,0)
        if count==0 or key not in (b"UID",b"GID",b"MOD",b"FLG",b"MTM",b"DAT",b"AFT",b"AFR"):
            raise IntegrityError("Unknown OTA archive field")
        require(i+count<=len(info), "Bad OTA field length")
        if key==b"DAT":
            require(size is None and kind in (b"A",b"B",b"C") and info[4]==70,
                    "Duplicate or invalid OTA data field")
            size=int.from_bytes(info[i:i+count],"little")
        i+=count
    require(i==len(info) and (size or 0)<=8*MiB,"Bad OTA archive header")
    return name,info[4],size or 0,target


def _scan(src,rows,files,remaining,aliases,prefix=BASE,*,context=None):
    stream=_Payload(_pbzx(src))
    seen=False
    for record in range(250000):
        if record%128==0:
            check_read(network=True)
        entry=_entry(stream)
        if not entry:
            return
        name,kind,length,target=entry
        if not name.startswith(prefix):
            if seen and name>prefix:
                if context is not None:
                    context.tail(stream,entry)
                return
            skip=stream.take(length)
            if context is not None:
                context.take(name,kind,skip)
            del skip
            continue
        seen=True
        require(name.isascii(), "Invalid OTA file name")
        name=name[len(prefix):].decode("ascii")
        if name.split("/")[0] in SKIP or name.startswith("._"):
            skip=stream.take(length)
            if context is not None:
                context.take(entry[0],kind,skip)
            del skip
            continue
        require(name in rows,"Extra OTA carrier file")
        if kind==76:
            require(isinstance(rows[name],str) and target==rows[name].encode("ascii"),
                    "Bad OTA link")
            continue
        if kind==68:
            require(rows[name] is None,"Bad OTA directory")
            continue
        require(name in remaining and name not in files and name not in aliases and
                rows[name][0]==length,"Unexpected OTA file or size")
        buf=stream.take(length)
        if cksum(buf)!=rows[name][1]:
            raise IntegrityError("OTA carrier checksum mismatch")
        files[name]=buf
        remaining.remove(name)
        if not remaining:
            if context is not None:
                context.tail(stream)
            return
    raise IntegrityError("Excessive OTA record count")


def collect(archive,progress,*,tablet=False,context=None):
    prefix=PAD_BASE if tablet else BASE
    progress("Сверяем список файлов обновления Apple…")
    inventory=member(archive,"AssetData/post.bom",64*MiB)
    rows=bom_carriers(inventory,prefix)
    links=member(archive,"AssetData/payloadv2/links.txt",16*MiB)
    aliases=hardlinks(links,rows,prefix)
    if context is not None:
        context.prepare(inventory,links,prefix)
    del inventory,links
    wanted={name for name,meta in rows.items() if isinstance(meta,tuple)}
    require(1<=len(wanted)<=18000 and sum(rows[n][0] for n in wanted)<=64*MiB,
            "Unsupported OTA carrier data size")
    remaining=wanted-set(aliases)
    files={}
    parts=sorted(f.filename for f in archive.infolist()
                 if re.fullmatch(r"AssetData/payloadv2/payload\.[0-9]{3}",f.filename))
    require(3<=len(parts)<=128 and parts[0].endswith(".000"),"Unsupported OTA layout")
    # Most releases put small files in .000 and larger profiles in
    # the final two parts. Early iPadOS 18 releases also used .001 and
    # the third part from the end. Never walk the rest of the OS payload.
    order=[parts[0],parts[-1],parts[-2]]
    if archive.getinfo(parts[0]).file_size<MiB and archive.getinfo(parts[1]).file_size<=32*MiB:
        order.extend((parts[1],parts[-3]))
    for name in dict.fromkeys(order):
        if not remaining:
            break
        progress("Читаем файлы системы · проверено "+str(len(files))+" из "+str(len(wanted)-len(aliases))+"…")
        part=_zipitem(archive,name,512*MiB)
        with archive.open(part) as unbuffered:
            with io.BufferedReader(unbuffered,buffer_size=2*MiB) as source:
                _scan(source,rows,files,remaining,aliases,prefix,context=context if name==parts[0] else None)
    require(not remaining, "OTA layout incomplete for the selected build")
    for name,original in aliases.items():
        require(original in files and original not in aliases,"Unresolved OTA file")
        files[name]=files[original]
    require(set(files)==wanted,"Incomplete OTA carrier tree")
    return rows,files
