from pathlib import Path
import json,shutil,re,sys,hashlib,struct,subprocess,zlib
import zipfile
import xml.etree.ElementTree as ET
if not __debug__:raise RuntimeError('Assertions required')
root=Path(__file__).resolve().parents[1]
src=Path(sys.argv[1]).resolve();tag=sys.argv[2];out=Path(sys.argv[3]).resolve()
assert src.parent==root/'artifacts' and out.is_relative_to(root/'artifacts') and re.fullmatch('[a-z0-9_]+',tag)
meta=json.loads((src/'package.json').read_bytes())
def sha(path):
 with path.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
version=ET.parse(root/'app/CarrierSelector.csproj').findtext('./PropertyGroup/Version')
assert version and re.fullmatch(r'\d+\.\d+\.\d+',version)
assert meta['package']==f'CarrierPrism-{version}-Portable-Windows-x64.zip'
bundle=src/meta['package']
exe=src/'Portable/CarrierPrism.exe'
assert all(p.resolve(strict=True)==p for p in (bundle,exe,src/'package.json'))
assert bundle.stat().st_size==meta['packageBytes'] and sha(bundle)==meta['packageSha256']
assert exe.stat().st_size==meta['exeBytes'] and sha(exe)==meta['exeSha256']
with zipfile.ZipFile(bundle) as archive:
 assert len({name.casefold() for name in archive.namelist()})==len(archive.infolist())==meta['entries']==163
 for key,field in [('CarrierPrism.exe','exeSha256'),('README.txt','readmeSha256')]:
  assert archive.getinfo(key).file_size==(src/'Portable'/key).stat().st_size
  with archive.open(key) as raw:
   assert hashlib.file_digest(raw,'sha256').hexdigest()==meta[field]==sha(src/'Portable'/key)
 assert archive.read('README.txt').decode('utf-8-sig').splitlines()==(root/'dev/readme82.txt').read_text('utf-8-sig').splitlines()
doc=(root/'dev/details82.txt').read_text('utf-8').strip().replace('{{ZIP_HASH}}',meta['packageSha256']).replace('{{EXE_HASH}}',meta['exeSha256']).replace('{{MB}}',str(round(meta['packageBytes']/1048576,1)).replace('.',','))
assert '{{' not in doc and '}}' not in doc and '8.1.0' not in doc and '8.0.0' not in doc and len(doc)<20000
assert doc.count('[spoiler=')==doc.count('[/spoiler]')==6
for a in ['url','code','b','size']:
 assert doc.count('['+a+('=' if a in ('url','size') else ']'))==doc.count('[/'+a+']')
assert doc.count('[url=')==9
assert doc.startswith(f'[size=3][b]CarrierPrism {version} ') and f'/download/v{version}/{bundle.name}]' in doc
assert 'iOS 27.4 beta 1 (24D5036l)' in doc and 'Мастер' in doc and 'iPadOS 27.4 beta 1 (24D5036l)' in doc and 'Добавить в кеш' in doc
assert 'C:\\Users' not in doc and 'C:\\Carrier' not in doc
att=out/'Вложения'
att.mkdir(parents=True,exist_ok=False)
(out/'Release-details.txt').write_bytes((doc+'\n').replace('\n','\r\n').encode('utf-8-sig'))
news=(root/'dev/post82.txt').read_text('utf-8').strip()
assert news.count('[url=')==news.count('[/url]')==2 and '[attachment' not in news and '/download/' not in news
assert f'/releases/tag/v{version}]Релиз v{version} на GitHub' in news and 'p=146515540]Шапка темы' in news
(out/'4PDA-post.txt').write_bytes((news+'\n').replace('\n','\r\n').encode('utf-8-sig'))
shutil.copyfile(bundle,att/bundle.name)
screens=json.loads((root/'dev/gallery.json').read_bytes())
assert len(screens)==4
for i,(mode,key,name,_,_) in enumerate(screens,1):
 assert all(re.fullmatch('[a-zA-Z0-9-]+',part) for part in (mode,key,name))
 folder=root/'tmp'/(tag+mode)
 assert folder.resolve()==folder
 assert (folder/'lab.log').read_text('utf-8').strip().splitlines()[-1]=='PASS '+mode
 assert (folder/'trace.log').stat().st_size==0
 img=folder/(key+'.png')
 assert img.resolve()==img and img.stat().st_size<=8*1024*1024
 data=img.read_bytes()
 assert data[:8]==b'\x89PNG\r\n\x1a\n'
 pos=8
 chunks=[]
 while pos<len(data):
  size,kind=struct.unpack_from('>I4s',data,pos)
  assert kind in (b'IHDR',b'IDAT',b'IEND',b'sRGB',b'pHYs',b'gAMA')
  assert pos+12+size<=len(data)
  assert zlib.crc32(data[pos+4:pos+8+size])==struct.unpack_from('>I',data,pos+8+size)[0]
  chunks.append(kind)
  pos+=size+12
 assert chunks[0]==b'IHDR' and chunks[-1]==b'IEND' and b'IDAT' in chunks
 assert chunks.count(b'IHDR')==chunks.count(b'IEND')==1
 target=att/f'{i:02}-{name}.png'
 target.write_bytes(data)
 assert sha(target)==sha(img)
assert len(list(att.iterdir()))==5 and sha(att/bundle.name)==meta['packageSha256']
subprocess.run([sys.executable,'-I','-B',root/'dev/preview82.py',out],cwd=root,check=True)
print('PASS',len(doc),'characters',len(doc.encode('utf-8')),'UTF-8 bytes',doc.count('[url='),'links',doc.count('[spoiler='),'spoilers')
