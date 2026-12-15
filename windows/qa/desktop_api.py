"""Check eager x64 PE imports against Microsoft Windows 10 SDK 19041.5.

Use the unpacked publish folder, not the compressed single-file EXE. This is
a static check only. It cannot cover delay-load calls, DWM flags, or drivers.
"""
from pathlib import Path
import collections,hashlib,zipfile,sys,json
import pefile
if len(sys.argv)!=4:
 raise SystemExit('desktop_api.py PUBLISH_DIRECTORY SDK_NUPKG REPORT_JSON')
sdk=Path(sys.argv[2])
assert hashlib.sha256(sdk.read_bytes()).hexdigest()=='ee8b7bc43ed58d17be795c8062ad32e355847aadad7dc8096cc04ccd1f2fdc2e'
api=collections.defaultdict(set)
symbols=collections.defaultdict(set)
with zipfile.ZipFile(sdk) as z:
 for name in z.namelist():
  if not name.lower().endswith('.lib'):continue
  b=z.read(name)
  if b[:8]!=b'!<arch>\n':continue
  offset=8
  while offset<len(b)-60:
   n=int(b[offset+48:offset+58].strip())
   p=offset+60
   offset=p+n+(n&1)
   if b[p:p+4]!=b'\0\0\xff\xff' or n<22 or b[p+4:p+6]!=b'\0\0':continue
   pair=b[p+20:p+n].split(b'\0')
   if len(pair)<3:continue
   fn=pair[0].decode('ascii','ignore')
   lib=pair[1].decode('ascii','ignore').lower()
   if not lib.endswith('.dll'):continue
   api[lib].add(fn)
   symbols[fn].add(lib)
print('SDK',len(api),'DLLs',len(symbols),'symbols')
base=Path(sys.argv[1])
files=[p for p in base.rglob('*') if p.suffix.lower() in ('.dll','.exe','.pyd') and 'data' not in {k.lower() for k in p.parts} and p.is_file()]
if len(files)<5:raise ValueError('Expected the complete expanded x64 publish directory')
bundled={f.name.lower() for f in files}
used=collections.defaultdict(set)
local=collections.defaultdict(set)
ms=collections.Counter()
targets=collections.Counter()
native=0
for file in files:
 with pefile.PE(str(file),fast_load=True) as pe:
  subsys=(pe.OPTIONAL_HEADER.MajorSubsystemVersion,pe.OPTIONAL_HEADER.MinorSubsystemVersion)
  assert subsys<=(10,0),(file,subsys)
  ms[subsys]+=1
  pe.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_IMPORT']])
  interesting=False
  for ent in getattr(pe,'DIRECTORY_ENTRY_IMPORT',[]):
   lib=ent.dll.decode('ascii').lower()
   for imported in ent.imports:
    fn=imported.name.decode('ascii') if imported.name else '#'+str(imported.ordinal)
    if lib in bundled:
     local[lib,fn].add(file.name)
     continue
    if lib!='mscoree.dll':interesting=True
    used[lib,fn].add(file.name)
    targets[lib]+=1
  if interesting:native+=1
res={'sdk':'10.0.19041.5','files':len(files),'native':native,'subsystems':{str(k):v for k,v in ms.items()},'local':len(local),'windows':len(used),'match':0,'alternate':0,'extras':{}}
for (dll,fn),clients in sorted(used.items()):
 if fn in api[dll]:res['match']+=1
 elif fn in symbols:res['alternate']+=1
 else:res['extras'].setdefault(dll,{})[fn]=sorted(clients)
# The SDK has no import library for ProcessPrng (Windows 8+) or
# _CorDllMain (the CLR entry point provided by mscoree on Windows).
known={('bcryptprimitives.dll','ProcessPrng'),('mscoree.dll','_CorDllMain')}
unknown={(dll,name) for dll,functions in res['extras'].items() for name in functions}-known
Path(sys.argv[3]).write_text(json.dumps(res,indent=2)+'\n','utf-8')
print({k:v if k!='extras' else sum(map(len,v.values())) for k,v in res.items()})
for k,v in res['extras'].items():print(k,len(v),','.join(list(v)[:14]))
if unknown:raise SystemExit('Review unrecognized imports: '+str(sorted(unknown)))
