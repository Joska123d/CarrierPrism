"""Build the public portable payload from a fresh publish; never copy a user's Data."""
import tempfile
import argparse,hashlib,zipfile,sys,json,shutil,os
from pathlib import Path,PurePosixPath
ROOT=Path(__file__).resolve().parents[1]
NAME='CarrierPrism-8.14.0-Portable-Windows-x64.zip'
STAMP=(2026,12,24,0,0,0)
BINARY='CarrierPrism.exe'
ORIGIN='7fbae4b4428484866701b15244394f0056943c43825158255731bafe60efb880'
def digest(path):
    with path.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def windows(value):
    return value.replace('\r\n','\n').replace('\n','\r\n').encode('utf-8-sig')
def member(name):
    key=PurePosixPath(name)
    if not name or ':' in name or '\\' in name or key.is_absolute() or '..' in key.parts or str(key)!=name:
        raise ValueError(name)
    return name
def put(out,key,raw):
    info=zipfile.ZipInfo(member(key),STAMP)
    info.create_system=0
    info.external_attr=0x20
    # Standard Deflate also saves space on the single-file app. Keep the
    # identical archive on the forum and in GitHub releases.
    out.writestr(info,raw,compress_type=zipfile.ZIP_DEFLATED,compresslevel=9)
def profile_counts(files, catalog_bytes):
    """Count complete carrier variants, not individual .plist or signature files."""
    catalog=json.loads(catalog_bytes)
    declared={row['path'] for family in catalog['families'] for row in family['donors']}
    declared.add(catalog['revert']['path'])
    if len(set(s.casefold() for s in files))!=len(files) or 'catalog.json' not in files:
        raise ValueError('Duplicate name or missing factory catalog')
    variants={}
    for path in files:
        if path=='catalog.json':
            continue
        parts=PurePosixPath(member(path)).parts
        if not (len(parts)==3 or (len(parts)==4 and parts[2]=='signatures')) or not parts[1].endswith('.bundle'):
            raise ValueError('Unexpected factory path')
        variants.setdefault('/'.join(parts[:2]),set()).add('/'.join(parts[2:]))
    if set(variants)!=declared or any(not {'Info.plist','carrier.plist'}<=s for s in variants.values()):
        raise ValueError('Incomplete or unreferenced factory bundle')
    return dict(profileFiles=len(files), profiles=len(variants),
                profileNames=len({PurePosixPath(p).name for p in variants}))

def prepare(exe,destination):
    """Expose the release directory only after all checks and receipts succeed."""
    dest = destination.absolute()
    parent = dest.parent
    if (parent.resolve(strict=True) != parent or
            not parent.is_relative_to(ROOT / 'artifacts') or
            dest.name in ('', '.', '..') or os.path.lexists(dest)):
        raise ValueError('Use a new local artifacts subdirectory')
    with tempfile.TemporaryDirectory(prefix='.packing-',dir=parent) as tmp:
        pending = Path(tmp) / 'complete'
        _prepare(exe,pending)
        # Re-read the completed record. The ZIP can still have changed
        # since it was unpacked (for example if another writer intervened).
        receipt = json.loads((pending/'package.json').read_bytes())
        if (receipt.get('package') != NAME or receipt.get('packageSha256') != digest(pending/NAME)
                or receipt.get('exeSha256') != digest(exe) or
                receipt.get('exeSha256') != digest(pending/'Portable'/BINARY)):
            raise ValueError('Staged package changed')
        if os.path.lexists(dest):
            raise FileExistsError(dest)
        pending.rename(dest)  # On Windows a concurrent new destination wins.
    print(json.dumps(receipt,indent=2))


def _prepare(exe,destination):
    exe=exe.resolve(strict=True)
    if exe.name!=BINARY or not exe.is_relative_to(ROOT/'artifacts') or any(p!=exe for p in exe.parent.iterdir()):
        raise RuntimeError('Expected a clean single-file publish in artifacts')
    if not destination.resolve().is_relative_to(ROOT/'artifacts'):raise RuntimeError('Use a new artifacts subdirectory')
    profiles=ROOT/'artifacts/portable/profiles.zip'
    origin=Path(os.environ['CS_ORIGIN'])
    if digest(origin)!=ORIGIN:raise RuntimeError('Unknown base archive')
    output=destination/'Portable'
    destination.mkdir(exist_ok=False)
    output.mkdir()
    path=destination/NAME
    sums={}
    with zipfile.ZipFile(path,'x') as out,zipfile.ZipFile(profiles) as data,zipfile.ZipFile(origin) as old:
        main=exe.read_bytes()
        if main[:2]!=b'MZ':raise ValueError('Not a PE')
        put(out,BINARY,main)
        put(out,'README.txt',windows((ROOT/'dev/readme82.txt').read_text('utf-8')))
        prefix='CarrierSelector/_internal/embedded_catalog/'
        source={x.removeprefix(prefix)for x in old.namelist() if x.startswith(prefix) and not x.endswith('/')}
        if len(data.namelist())!=161 or source!=set(data.namelist()):raise ValueError('Factory file set mismatch')
        counts=profile_counts(data.namelist(),data.read('catalog.json'))
        for file in sorted(source):
            name=member(file)
            if name!='catalog.json' and '.bundle/' not in name:raise ValueError(name)
            content=data.read(name)
            if old.read(prefix+file)!=content:raise ValueError('Changed profile')
            put(out,'Data/Profiles/'+name,content)
    with zipfile.ZipFile(path) as check:
        keys=check.namelist()
        if len(keys)!=163 or len({k.casefold() for k in keys})!=163:raise ValueError('File count')
        if {k.split('/')[0] for k in keys}!={BINARY,'Data','README.txt'}:raise ValueError('Unexpected root')
        for k in keys:
            dest=output/member(k)
            dest.parent.mkdir(exist_ok=True,parents=True)
            with check.open(k) as f,dest.open('xb') as disk:shutil.copyfileobj(f,disk)
            sums[k]=digest(dest)
            if hashlib.sha256(check.read(k)).hexdigest()!=sums[k]:raise ValueError(k)
    if sums[BINARY]!=digest(exe):raise ValueError('Mismatched exe')
    record=dict(package=path.name,packageSha256=digest(path),packageBytes=path.stat().st_size,
                exeSha256=sums[BINARY],exeBytes=exe.stat().st_size,readmeSha256=sums['README.txt'],
                entries=len(sums),upstreamSha256=ORIGIN,**counts)
    (destination/'package.json').write_text(json.dumps(record,indent=2)+'\n','utf-8')
    (destination/'contents.sha256').write_text(''.join(f'{v}  {k}\n' for k,v in sums.items()),'utf-8')

if __name__=='__main__':
    a=argparse.ArgumentParser()
    a.add_argument('exe',type=Path);a.add_argument('output',type=Path)
    p=a.parse_args()
    prepare(p.exe,p.output)
