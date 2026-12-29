"""Build the portable, self-contained adapter. Inputs come only from the pinned SDK,
its isolated PyPI wheels, project sources, and the stock public v7 archive."""
from __future__ import annotations
from pathlib import Path, PurePosixPath
from importlib import metadata
import os, sys, hashlib, zipfile, json, shutil
import PyInstaller
from PyInstaller.archive.writers import ZlibArchiveWriter
from PyInstaller.archive.readers import ZlibArchiveReader
from module_sources import check_sources
top=Path(__file__).resolve().parents[1]
dist=top/'artifacts/portable'
kit=Path(sys.base_prefix).resolve()
source=top/'engine'
runtime=dist/'CarrierEngine'
origin_sha='7fbae4b4428484866701b15244394f0056943c43825158255731bafe60efb880'
stamp=(2026,12,14,0,0,0)

def sha(file):
    with open(file,'rb') as f: return hashlib.file_digest(f,'sha256').hexdigest()
def put(z,name,data,store=False):
    key=PurePosixPath(name)
    if (str(key)!=name or key.is_absolute() or '..' in key.parts or ':' in name or '\\' in name
        or name in z.NameToInfo):raise ValueError(name)
    z.writestr(zipfile.ZipInfo(name,stamp),data,compress_type=zipfile.ZIP_STORED if store else zipfile.ZIP_DEFLATED)
def save(file,content):
    if file.exists() and file.read_bytes()==content:return
    file.parent.mkdir(parents=True,exist_ok=True)
    file.write_bytes(content)
def public_labels():
    # Build the support vocabulary from shipped sources only. Importing the
    # adapter here would also load its settings and network dependencies.
    import ast, re
    def constant(file,name):
        tree=ast.parse((source/'lib'/file).read_bytes())
        return next(ast.literal_eval(n.value) for n in tree.body if isinstance(n,ast.Assign)
                    and any(isinstance(t,ast.Name) and t.id==name for t in n.targets))
    labels=constant('device_art.py','MODELS')
    labels.update({key:data[1] for key,data in constant('carrier_cdn/tablets.py','TABLETS').items()})
    labels['iPhone14,6']='iPhone SE (3-го поколения)'
    public=json.loads((top/'app/Assets/Builds.json').read_bytes())
    if not public.keys()<=labels.keys():raise ValueError('Missing public device names')
    with zipfile.ZipFile(source/'AppleCatalogs.zip') as archive:
        names=json.loads(archive.read('names.json'))
    if not all(re.fullmatch(r'[A-Za-z0-9._+-]{1,100}\.bundle',n) and not re.search(r'[0-9]{7}',n) for n in names):
        raise ValueError('Check the public package names')
    data=dict(models=labels,packages=sorted({n.removesuffix('.bundle') for n in names}))
    save(dist/'PublicLabels.json',json.dumps(data,ensure_ascii=False,sort_keys=True).encode())
    operators=constant('profile_info.py','CARRIER_LABELS')
    if (type(operators) is not tuple or not 1<=len(operators)<=8192 or len(set(operators))!=len(operators)
            or not all(type(v) is str and 0<len(v)<=24 and v.strip()==v and not re.search(
                r'[<>\x00-\x1f|@%#?=]|[0-9]{5,}',v) for v in operators)):
        raise ValueError('Check the operator labels')
    save(dist/'CarrierNames.json',json.dumps(operators,ensure_ascii=False,separators=(',',':')).encode())
    public=constant('profile_info.py','MMS_CENTERS')
    if type(public)is not tuple or not 1<=len(public)<=1296 or len(set(public))!=len(public):
        raise ValueError('Check the static MMS entries')
    messages=[]
    for uri,size,recipients,dimension,rate,proxy in public:
        if (type(uri)is not str or not 1<=len(uri)<=95 or '..'in uri or re.search('[0-9]{6}',uri)
                or not re.fullmatch(r'(?:https?://)?[a-zA-Z0-9.-]+(?::\d{1,5})?(?:/[A-Za-z0-9_./-]*)?\??',uri)
                or not all(type(n)is int and 0<=n<2**31 for n in (size,recipients,dimension,rate))
                or type(proxy)is not bool):
            raise ValueError('Unexpected public MMS setting')
        messages.append(dict(address=uri,size=size,recipients=recipients,dimension=dimension,rate=rate,proxy=proxy))
    save(dist/'MessageCenters.json',json.dumps(messages,separators=(',',':')).encode())

def standard():
    origin=Path(os.environ['CS_ORIGIN'])
    if sha(origin)!=origin_sha:raise ValueError('Different v7 archive')
    cat='CarrierSelector/_internal/embedded_catalog/'
    phones='CarrierSelector/_internal/assets/device-fronts/'
    with zipfile.ZipFile(origin) as old,zipfile.ZipFile(dist/'profiles.zip','w') as new:
        for i in sorted(old.namelist()):
            if i.endswith('/'):continue
            if i.startswith(cat):
                key=i.removeprefix(cat)
                if key!='catalog.json' and '.bundle/' not in key:raise ValueError(key)
                put(new,key,old.read(i))
            elif i.startswith(phones) and i.endswith('.png'):
                save(dist/'fronts'/PurePosixPath(i).name,old.read(i))
        assert 'catalog.json' in new.namelist()
        print('Factory files',len(new.namelist()),'fronts',len(list((dist/'fronts').glob('*.png'))))
def libraries(data,analysis):
    files={}
    for name,file,kind in [*data['binaries'],*data['datas']]:
        name=name.replace('\\','/')
        # Windows 10 and Windows 11 already include the universal CRT. Never copy a DLL from the host PATH.
        if name.lower().startswith('api-ms-win-') or name.lower()=='ucrtbase.dll':continue
        if name.startswith('pymobiledevice3/') and name!='pymobiledevice3/resources/notifications.txt':continue
        if name.endswith(('/INSTALLER','/REQUESTED','/RECORD','/WHEEL','/py.typed')):continue
        # Ship the complete importable IANA package inside the pinned adapter.
        # Avoid extracting, reopening and locking hundreds of tiny resources.
        if name.startswith('tzdata/'):continue
        src=Path(file).resolve(strict=True)
        allowed=src.is_relative_to(kit) or (name=='base_library.zip' and src==analysis.parent/'base_library.zip')
        if not allowed or src.suffix.lower() in {'.py','.pyc','.exe','.cmd','.bat','.pth'}:
            raise ValueError([name,src])
        path=(runtime/name).resolve()
        if not path.is_relative_to(runtime) or name in files:raise ValueError(name)
        save(path,src.read_bytes())
        files[name]=sha(path)
    return files

def timezones(z,data):
    root=(kit/'Lib/site-packages/tzdata').resolve(strict=True)
    if not root.is_relative_to(kit):raise ValueError('Unexpected tzdata root')
    names=set()
    for path in sorted(root.rglob('*')):
        relative=path.relative_to(root)
        if '__pycache__' in relative.parts or path.is_dir():continue
        if path.resolve(strict=True)!=path or path.is_symlink():raise ValueError(relative)
        if relative.name.endswith('.py') and relative.name!='__init__.py':raise ValueError(relative)
        name='tzdata/'+relative.as_posix()
        names.add(name)
        put(z,name,path.read_bytes())
    inventory={name.replace('\\','/') for name,_,_ in data['datas'] if name.replace('\\','/').startswith('tzdata/')}
    if not inventory or not inventory<=names:raise ValueError('Incomplete time zone inventory')
    # All entries and importable modules must be readable through the same
    # zipimport resource loader. A split namespace silently loses nested zones.
    for key in (root/'zones').read_text('utf-8').splitlines():
        if not key or 'tzdata/zoneinfo/'+key not in names:raise ValueError('Missing zone')

def pack(data):
    essential=check_sources(source,data)
    rows=[];code={}
    modules=dist/'Modules.pyz'
    for name,file,kind in sorted(data['pure']):
        if name=='tzdata' or name.startswith('tzdata.'):continue
        if file=='-':
            rows.append((name,'-',kind));continue
        src=Path(file).resolve(strict=True)
        if src.parent==source:continue
        if not (src.is_relative_to(kit) or src.is_relative_to(source/'lib')):raise ValueError(src)
        path=name.replace('.','/')+('/__init__.py' if src.name=='__init__.py' else '.py')
        rows.append((name,path,kind))
        code[name]=compile(src.read_bytes(),path,'exec',dont_inherit=True,optimize=0)
    ZlibArchiveWriter(str(modules),rows,code)
    reader=ZlibArchiveReader(str(modules))
    assert set(reader.toc)=={r[0] for r in rows}
    # Check every local library. A new lazily imported provider is easy to
    # omit from the frozen build even if the source tests imported it.
    missing=essential-set(reader.toc)
    if missing:raise RuntimeError('Refresh module inventory before packaging: '+', '.join(sorted(missing)))
    for name in essential:
        expected=code[name]
        if reader.extract(name)!=expected:
            raise RuntimeError('Wrong module in compiled archive: '+name)
    assert not {'gui_app','catalog_ui','tkinter','appearance','ui_checks'}&set(reader.toc)
    if any(n=='PIL' or n.startswith('PIL.')for n in reader.toc):raise RuntimeError('Legacy image codecs included')
    items={'struct.py':kit/'Lib/struct.py'}
    for p in (Path(PyInstaller.__file__).parent/'loader').glob('py*.py'):items[p.name]=p
    for p in source.glob('*.py'):
        if p.name in items: raise ValueError(p.name)
        items[p.name]=p
    archive=runtime/'Adapter.zip'
    with zipfile.ZipFile(archive,'w') as z:
        put(z,'Modules.pyz',modules.read_bytes(),True)
        put(z,'Builds.json',(top/'app/Assets/Builds.json').read_bytes())
        for key,p in sorted(items.items()):
            val=p.read_bytes()
            compile(val,key,'exec')
            put(z,key,val,True)
        timezones(z,data)
    with archive.open('rb') as f:
        f.seek(41);assert f.read(4)==b'PYZ\0'
    with zipfile.ZipFile(archive) as z:assert not z.testzip() and z.read('Modules.pyz')==modules.read_bytes()
    print(len(reader.toc),'modules,',len(items),'adapter files')
    return sha(archive)
def notices():
    # Keep notices for the complete toolchain, including the code used to build the adapter.
    with zipfile.ZipFile(dist/'Transport.zip','w') as z:
        put(z,'CPython/LICENSE.txt',(kit/'LICENSE.txt').read_bytes())
        versions=['CPython '+sys.version.split()[0]]
        for d in sorted(metadata.distributions(),key=lambda d:d.metadata['Name'].lower()):
            name=d.metadata['Name']
            if not Path(d.locate_file('')).resolve().is_relative_to(kit):raise RuntimeError('Non-venv distribution')
            versions.append(f'{name} {d.version}')
            # Wheel metadata may declare a README as a notice. Conversely,
            # typeshed's "authorization_server.pyi" is not an authors file.
            declared={PurePosixPath(h).as_posix() for h in d.metadata.get_all('License-File',[])}
            included=set()
            for key in sorted(d.files or []):
                leaf=key.name.casefold()
                metadata_path=key.as_posix().partition('.dist-info/')[2]
                declared_path=metadata_path.removeprefix('licenses/')
                if not metadata_path.startswith('licenses/') and declared_path not in declared and not any(
                    term in leaf for term in ('license','licence','authors','notice','copying','copyright')
                ) and leaf.split('.')[0]!='author':continue
                if key.is_absolute() or '..' in key.parts or key.suffix.lower() in {
                    '.py','.pyi','.pyd','.pyc','.js','.dll','.exe'
                }:continue
                if not key.locate().is_file():continue
                put(z,name+'/'+str(key),key.locate().read_bytes())
                included.add(declared_path or key.as_posix())
            if declared-included:
                raise RuntimeError(f'{name}: missing license notices {sorted(declared-included)}')
            if not included:
                md=d.read_text('METADATA') or ''
                put(z,name+'/METADATA.txt',md.encode('utf-8'))
        put(z,'Versions.txt',('\n'.join(versions)+'\n').encode())
def payload(files):
    """Keep the pinned adapter seekable, with one stable order across builds."""
    bundle=dist/'EnginePayload.zip'
    with zipfile.ZipFile(bundle,'w') as archive:
        for path,expected in sorted(files.items()):
            raw=(runtime/path).read_bytes()
            if hashlib.sha256(raw).hexdigest()!=expected:raise ValueError(path)
            put(archive,path,raw,store=path.endswith('.zip'))
    with zipfile.ZipFile(bundle) as archive:
        if archive.testzip() or set(archive.namelist())!=set(files):
            raise RuntimeError('Adapter archive incomplete')

def build():
    if not __debug__ or sys.version_info[:3]!=(3,15,3) or PyInstaller.__version__!='6.22.3' or os.environ.get('PYTHONHASHSEED')!='0':
        raise RuntimeError('CPython 3.15.3, PyInstaller 6.22.3, PYTHONHASHSEED=0 required')
    if kit!=top/'tmp/kit315':raise ValueError(kit)
    analysis=top/'tmp/pi315a/adapter/analysis.json'
    data=json.loads(analysis.read_bytes())
    runtime.mkdir(exist_ok=True,parents=True)
    standard()
    public_labels()
    files=libraries(data,analysis)
    files['Adapter.zip']=pack(data)
    # Read-only reference data, verified by the same embedded runtime manifest.
    reference='AppleCatalogs.zip'
    save(runtime/reference,(source/reference).read_bytes())
    files[reference]=sha(runtime/reference)
    if {p.relative_to(runtime).as_posix() for p in runtime.rglob('*') if p.is_file()} != set(files):
        raise ValueError('Unexpected files inside the generated CarrierEngine directory')
    save(dist/'engine.json',json.dumps(files,sort_keys=True,indent=1).encode('utf-8'))
    payload(files)
    notices()
    print(len(files),'runtime files, archive sha256',files['Adapter.zip'])
if __name__=='__main__':build()
