"""Package an unmodified folder-style CarrierPrismCross .NET 10 publish for glibc Linux.

python -I -B linux.py linux-x64 <publish-dir> <out-dir>
python -I -B linux.py linux-arm64 <publish-dir> <out-dir>
No target executables are launched. Python 3.10+ standard library only.
"""
import argparse
import gzip
import hashlib
import io
import json
import os
from pathlib import Path, PurePosixPath
import re
import runpy
import stat
import struct
import tarfile
import tempfile

HERE = Path(__file__).resolve().parent
APP = 'CarrierPrismCross'
ARCH = {'linux-x64': (62, 'ld-linux-x86-64.so.2'),
        'linux-arm64': (183, 'ld-linux-aarch64.so.1')}
# .NET's machine identifiers on the Linux runtime's ReadyToRun assemblies.
R2R = {'linux-x64': 0xfd1d, 'linux-arm64': 0xd11d}
APP_MACHINE = {'linux-x64': 0x8664, 'linux-arm64': 0xaa64}
RUNTIME = {'CarrierPrismCross.dll', 'CarrierPrismCross.deps.json', 'CarrierPrismCross.runtimeconfig.json',
           'System.Private.CoreLib.dll', 'libcoreclr.so', 'libhostpolicy.so', 'libhostfxr.so',
           'Avalonia.X11.dll', 'libSkiaSharp.so', 'libHarfBuzzSharp.so'}
DESKTOP = """[Desktop Entry]
Type=Application
Name=CarrierPrism Cross
Comment=Offline carrier profile guide
Comment[ru]=Автономный справочник профилей операторов
Exec=CarrierPrismCross
Icon=CarrierPrismCross
Terminal=false
Categories=Utility;
"""


def check(condition, message):
    if not condition:
        raise ValueError(message)


def sha(stream):
    digest = hashlib.sha256()
    for block in iter(lambda: stream.read(1024 * 1024), b''):
        digest.update(block)
    return digest.hexdigest()


def inspect_elf(data, name, rid):
    """Check all objects, including extensionless executables and versioned .so files."""
    machine, loader = ARCH[rid]
    check(len(data) >= 64 and data[:7] == b'\x7fELF\x02\x01\x01' and data[7] in (0, 3),
          f'{name}: expected ELF64 little-endian for Linux')
    kind, cpu, version, entry, offset = struct.unpack_from('<HHIQQ', data, 16)
    hsize, psize, count = struct.unpack_from('<HHH', data, 52)
    check(cpu == machine and kind in (2, 3) and version == 1, f'{name}: wrong ELF for {rid}')
    check(hsize == 64 and psize == 56 and count and offset >= hsize and
          offset + psize*count <= len(data), f'{name}: truncated ELF header table')
    executable = name in (APP, 'createdump')
    code = False
    interpreter = None
    for i in range(count):
        typ, flags, pos, addr, _, size, mem, _ = struct.unpack_from('<II6Q', data, offset + i*psize)
        if typ == 1:  # PT_LOAD
            check(size <= mem and pos + size <= len(data), f'{name}: invalid load segment')
            if flags & 1 and size and (not executable or addr <= entry < addr + size):
                code = True
        if typ == 3:  # PT_INTERP
            value = data[pos:pos+size]
            check(interpreter is None and len(value) == size and value.endswith(b'\0')
                  and b'\0' not in value[:-1], f'{name}: invalid interpreter record')
            interpreter = value[:-1]
            check(interpreter.startswith(b'/') and interpreter.endswith(b'/' + loader.encode()),
                  f'{name}: unexpected loader for {rid}')
    check(code, f'{name}: no executable load segment')
    if executable:
        check(entry and interpreter, f'{name}: missing entry point or dynamic loader')
    else:
        check(kind == 3, f'{name}: not a shared object')


def files(root):
    for folder, dirs, names in os.walk(root, onerror=raise_error):
        for leaf in sorted(dirs + names):
            item = Path(folder) / leaf
            rel = item.relative_to(root).as_posix()
            check(item.resolve() == item and not item.is_symlink() and
                  not getattr(item, 'is_junction', lambda: False)(), f'Unexpected link: {rel}')
            check(not leaf.startswith('.') and not any(ord(c)<32 or c in '\\:' for c in leaf),
                  f'Unexpected path: {rel}')
            if leaf in dirs:
                check(leaf.lower() not in ('data','qa','tmp','bin','obj'), f'Unexpected directory: {rel}')
                continue
            check(stat.S_ISREG(item.stat().st_mode), f'Non-regular file: {rel}')
            yield rel, item


def raise_error(err):
    raise err


def inspect_targeted_app(data, pe, clr):
    """A RID-specific publish can produce a platform-targeted, IL-only app DLL."""
    section_count = struct.unpack_from('<H', data, pe+6)[0]
    opt_size = struct.unpack_from('<H', data, pe+20)[0]
    sections = pe + 24 + opt_size
    check(clr+8 <= sections and sections + 40*section_count <= len(data),
          'Invalid application section table')
    rva, length = struct.unpack_from('<II', data, clr)
    check(length >= 72, 'Incomplete CLR header')
    for i in range(section_count):
        base, size, offset = struct.unpack_from('<III', data, sections + i*40 + 12)
        if base <= rva and rva+length <= base+size and offset+size <= len(data):
            position = offset + rva - base
            header_len = struct.unpack_from('<I', data, position)[0]
            flags = struct.unpack_from('<I', data, position+16)[0]
            # COMIMAGE_FLAGS_ILONLY, no 32-bit requirement/preference or native entry point.
            check(72 <= header_len <= length and flags & 1 and not (flags & 0x20012),
                  'Expected a managed IL-only CarrierPrismCross.dll')
            return
    raise ValueError('CLR header outside the application sections')


def inspect_publish(root, rid):
    entries = dict(files(root))
    missing = (RUNTIME | {APP}) - entries.keys()
    check(not missing, 'Incomplete self-contained publish: ' + ', '.join(sorted(missing)))
    check(len({n.casefold() for n in entries}) == len(entries), 'Case-colliding file names')
    deps = json.loads(entries[APP+'.deps.json'].read_bytes())
    target = deps['runtimeTarget']['name']
    check(target == '.NETCoreApp,Version=v10.0/'+rid and target in deps['targets'],
          'The .deps.json target does not match .NET 10 and ' + rid)
    config = json.loads(entries[APP+'.runtimeconfig.json'].read_bytes())['runtimeOptions']
    check(config.get('tfm') == 'net10.0' and not config.get('framework') and
          any(x['name'] == 'Microsoft.NETCore.App' and x['version'].startswith('10.')
              for x in config.get('includedFrameworks', [])), 'Expected self-contained .NET 10 runtime')
    native = []
    result = {}
    for name, path in entries.items():
        data = path.read_bytes()
        check(data, f'Empty file: {name}')
        elf = data.startswith(b'\x7fELF')
        so = bool(re.search(r'\.so(?:\.\d+)*$', name))
        if elf or so or name in (APP, 'createdump'):
            inspect_elf(data, name, rid)
            check(so or name in (APP, 'createdump'), f'Unrecognized ELF payload: {name}')
            native.append(name)
        elif name.endswith('.dll'):
            # Self-contained .NET uses PE/CLI also on Linux, not native Windows DLLs.
            check(len(data) >= 64 and data.startswith(b'MZ'), f'Invalid .NET image: {name}')
            pe = struct.unpack_from('<I', data, 60)[0]
            check(data[pe:pe+4] == b'PE\0\0' and pe+26 <= len(data), f'Invalid PE: {name}')
            machine = struct.unpack_from('<H', data, pe+4)[0]
            magic = struct.unpack_from('<H', data, pe+24)[0]
            targeted = name == APP+'.dll' and (machine, magic) == (APP_MACHINE[rid], 0x20b)
            check(targeted or (machine, magic) in ((0x14c, 0x10b), (R2R[rid], 0x20b)),
                  f'{name}: incompatible .NET assembly for {rid}')
            clr = pe + 24 + (112 if magic == 0x20b else 96) + 14*8
            check(magic in (0x10b,0x20b) and clr+8 <= len(data) and
                  all(struct.unpack_from('<II', data, clr)), f'Not a managed .NET assembly: {name}')
            if targeted:
                inspect_targeted_app(data, pe, clr)
        else:
            check(name in {APP+'.deps.json', APP+'.runtimeconfig.json', 'LICENSE.txt',
                           'THIRD-PARTY-NOTICES.txt'} or re.fullmatch(r'icudt[\w.-]*\.dat', name),
                  f'Unexpected publish file: {name}. Use a clean Linux publish without symbols.')
        mode = 0o755 if name in (APP, 'createdump') else 0o644
        result[name] = (path, mode, hashlib.sha256(data).hexdigest())
    return result, sorted(native)


def metadata(name, mode, size=0, directory=False):
    info = tarfile.TarInfo(name)
    info.mode = mode
    info.size = size
    info.type = tarfile.DIRTYPE if directory else tarfile.REGTYPE
    info.mtime = info.uid = info.gid = 0
    return info


def make_tar(path, entries):
    dirs = {str(d) for n in entries for d in PurePosixPath(APP, n).parents if str(d)!='.'}
    with path.open('xb') as raw, gzip.GzipFile(filename='', mode='wb', fileobj=raw,
                                              mtime=0, compresslevel=6) as compressed:
        with tarfile.open(fileobj=compressed, mode='w|', format=tarfile.PAX_FORMAT) as tar:
            for d in sorted(dirs):
                tar.addfile(metadata(d, 0o755, directory=True))
            for name, (source, mode, _) in sorted(entries.items()):
                data = source.read_bytes() if isinstance(source, Path) else source
                tar.addfile(metadata(APP+'/'+name, mode, len(data)), io.BytesIO(data))
    # Read the archive, including the gzip trailer, without extracting anything.
    wanted = {APP+'/'+name: (mode, digest) for name, (_, mode, digest) in entries.items()}
    with gzip.open(path, 'rb') as raw:
        with tarfile.open(fileobj=raw, mode='r|') as tar:
            for item in tar:
                if item.isdir():
                    check(item.name in dirs and item.mode == 0o755, 'Wrong directory entry')
                    dirs.remove(item.name)
                else:
                    check(item.isreg() and item.name in wanted, 'Unexpected archive member')
                    mode, digest = wanted.pop(item.name)
                    check(mode == item.mode and sha(tar.extractfile(item)) == digest,
                          'Mode or content changed: ' + item.name)
        while raw.read(1024*1024):
            pass
    check(not dirs and not wanted, 'Missing archive entries')


def package(rid, publish, out, desktop=True):
    check(rid in ARCH, 'Unsupported Linux target')
    root = Path(publish).resolve(strict=True)
    dest = Path(out).resolve()
    check(root.is_dir() and not dest.is_relative_to(root), 'Output must be outside publish directory')
    archive = dest / f'CarrierPrism-Cross-8.14.1-{rid}.tar.gz'
    check(not archive.exists() and not archive.is_symlink(), 'Output already exists: ' + archive.name)
    entries, native = inspect_publish(root, rid)
    notices = runpy.run_path(str(HERE/'notices.py'))['read_notices']()
    assets = {**notices, 'ORIGINAL-LICENSE': notices['Notices/ORIGINAL-LICENSE'],
              'README-Linux.md': (HERE/'README-Linux.md').read_bytes(),
              'CarrierPrismCross.png': (HERE.parent/'app/Assets/Brand.png').read_bytes()}
    check(assets['CarrierPrismCross.png'].startswith(b'\x89PNG\r\n\x1a\n'), 'Invalid Brand.png')
    if desktop:
        assets['CarrierPrismCross.desktop'] = DESKTOP.encode()
    for name, data in assets.items():
        check(name not in entries, 'Reserved package name: '+name)
        entries[name] = (data, 0o644, hashlib.sha256(data).hexdigest())
    dest.mkdir(exist_ok=True, parents=True)
    with tempfile.TemporaryDirectory(prefix='.prism-linux-', dir=dest) as tmp:
        staged = Path(tmp)/archive.name
        make_tar(staged, entries)
        with staged.open('rb') as f:
            digest = sha(f)
        # Windows rename and POSIX hardlink both fail rather than overwrite an existing result.
        if os.name == 'nt':
            staged.rename(archive)
        else:
            os.link(staged, archive)
    return dict(archive=archive.name, rid=rid, files=len(entries), bytes=archive.stat().st_size,
                sha256=digest, native=native, desktop=desktop)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('rid', choices=ARCH)
    parser.add_argument('publish_dir', type=Path)
    parser.add_argument('out_dir', type=Path)
    parser.add_argument('--no-desktop', action='store_true', help='Omit the optional menu entry template')
    args = parser.parse_args()
    try:
        result = package(args.rid, args.publish_dir, args.out_dir, not args.no_desktop)
    except (OSError, KeyError, TypeError, ValueError, tarfile.TarError) as err:
        parser.exit(1, f'Package failed: {err}\n')
    print(json.dumps(result, indent=2))

