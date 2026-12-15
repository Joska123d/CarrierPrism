from pathlib import Path
import json,shutil,re,sys,hashlib,zipfile,subprocess
root=Path(__file__).resolve().parents[1]
src=Path(sys.argv[1]).resolve();tag=sys.argv[2];out=Path(sys.argv[3]).resolve()
assert src.parent==root/'artifacts' and out.is_relative_to(root/'artifacts') and re.fullmatch('[a-z0-9_]+',tag)
meta=json.loads((src/'package.json').read_bytes())
def sha(path):
 with path.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
bundle=src/meta['package']
assert sha(bundle)==meta['packageSha256']
assert sha(src/'Portable/CarrierSelector.exe')==meta['exeSha256']
doc=(root/'dev/post82.txt').read_text('utf-8').strip().replace('{{ZIP_HASH}}',meta['packageSha256']).replace('{{EXE_HASH}}',meta['exeSha256']).replace('{{MB}}',str(round(meta['packageBytes']/1048576,1)).replace('.',','))
assert '{{' not in doc and '}}' not in doc and '8.1.0' not in doc and '8.0.0' not in doc and len(doc)<20000
assert doc.count('[spoiler=')==doc.count('[/spoiler]')==21
for a in ['url','code','b','size']:
 assert doc.count('['+a+('=' if a in ('url','size') else ']'))==doc.count('[/'+a+']')
assert doc.count('[url=')==36
assert len(re.findall(r'\d+ различи[йя] из 30',doc))==9
assert 'C:\\Users' not in doc and 'C:\\Carrier' not in doc
att=out/'Вложения'
att.mkdir(parents=True,exist_ok=False)
(out/'4PDA-post.txt').write_bytes((doc+'\n').replace('\n','\r\n').encode('utf-8-sig'))
shutil.copyfile(bundle,att/bundle.name)
for folder,key,name in [('handbook','main','01-Guide'),('handbook','comparison','02-Compare'),
     ('actualguide','actualfilter','03-Filters'),('actualguide','actualby','04-Belarus'),
     ('stable273','news','05-iOS'),('stable273','newer-profile','06-Download'),('actualtablet','ipad','07-iPad')]:
 folder=root/'tmp'/(tag+folder)
 assert 'PASS ' in (folder/'lab.log').read_text('utf-8') and (folder/'trace.log').stat().st_size==0
 img=folder/(key+'.png')
 assert img.read_bytes().startswith(b'\x89PNG')
 shutil.copyfile(img,att/(name+'.png'))
assert len(list(att.iterdir()))==8 and sha(att/bundle.name)==meta['packageSha256']
subprocess.run([sys.executable,'-B',root/'dev/preview82.py',out],check=True)
print('PASS',len(doc),'characters',len(doc.encode('utf-8')),'UTF-8 bytes',doc.count('[url='),'links',doc.count('[spoiler='),'spoilers')
