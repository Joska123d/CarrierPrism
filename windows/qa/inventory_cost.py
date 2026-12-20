"""Count actual disk reads, signature checks and rendering cost on a local fixture.
Use a populated QA cache for iPhone 17 Pro, iOS 27.2.1 (24B156).
Timing includes Python audit hooks. Compare runs only under similar conditions.
No network, phone, package writes or shortcuts in verification.
"""
from pathlib import Path
import os,sys,time,json,zipfile,hashlib,statistics,collections
from unittest.mock import patch
import argparse,tempfile,shutil
ROOT=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser(description='Measure a complete offline iPhone 17 Pro 24B156 catalogue in a disposable copy')
parser.add_argument('--cache',type=Path,required=True,help='Directory containing indexes and iPhone18,1')
parser.add_argument('--repeat',type=int,choices=range(1,21),default=5)
parser.add_argument('--output',type=Path)
config=parser.parse_args()
tmp=tempfile.TemporaryDirectory(prefix='CarrierPrism-cost-')
top=Path(tmp.name)
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
home=top/'Data'
cache=home/'cdn'
for sub in ['indexes','iPhone18,1/24B156']:
 shutil.copytree(config.cache/sub,cache/sub,symlinks=True)
with zipfile.ZipFile(ROOT/'artifacts/portable/profiles.zip')as stock:
 assert all((home/'Profiles'/f).resolve().is_relative_to(home/'Profiles') for f in stock.namelist())
 stock.extractall(home/'Profiles')
sys._carrier_home=home
for k in ('HOME','USERPROFILE','LOCALAPPDATA','APPDATA'):os.environ[k]=str(home.parent)
os.environ.update(CARRIER_CDN_DISABLE="0", CARRIER_CDN_OFFLINE="1", CARRIER_CDN_BUNDLE_ROOT="",
                 CARRIER_CDN_INDEX_ROOT=str(cache/'indexes'), CARRIER_CDN_CACHE_ROOT=str(cache),
                 CARRIER_CDN_METADATA_ROOT=str(cache/'metadata'),USBMUXD_SOCKET_ADDRESS='127.0.0.1:0')
import carrier_app as core
from carrier_cdn import integration
import cs_packages as pk
from gui_backend import Engine
from tools import build_selector_ipcc
engine=Engine(core)
assert integration.provider().offline and integration.provider().cache.root==cache
stats=collections.Counter()
def audit(ev,args):
 if ev=='open' and type(args[0])is str and '.bundle.entry' in args[0]:
  stats['opens']+=1
  if args[0].endswith('carrier.plist') and 'signatures' not in args[0]:stats['carrier']+=1
 if ev=='os.scandir' and '.bundle.entry' in str(args[0]):stats['scandir']+=1
sys.addaudithook(audit)
verify=build_selector_ipcc.verify_apple_signatures
def observed(*a,**kw):
 stats['verifications']+=1
 return verify(*a,**kw)
class Request:
 def stopped(self):return False
 def meter(self,*a,**k):pass
 def log(self,*a,**k):pass
 def send(self,*a,**k):pass
 def received(self,*a,**k):pass
req=Request()
t=dict(product='iPhone18,1',hardware='V53AP',version='27.2.1',build='24B156')
def run():
 stats.clear()
 start=time.perf_counter(),time.process_time()
 with patch.object(build_selector_ipcc,'verify_apple_signatures',observed),patch.object(core,'program_root',return_value=home.parent):
  x=pk.enumerate_rows(engine,t,req)
 elapsed=time.perf_counter()-start[0];cpu=time.process_time()-start[1]
 b=json.dumps(x['rows'],ensure_ascii=False,sort_keys=True).encode()
 saved=[r for r in x['rows']if r['state']=='saved']
 stats.update(rows=len(x['rows']),saved=len(saved))
 result=dict(seconds=round(elapsed,4),cpu=round(cpu,4),rowsHash=hashlib.sha256(b).hexdigest(),**stats)
 print(json.dumps(result),flush=True)
 assert len(saved)==679 and len(x['rows'])==681 and stats['verifications']==679,x['summary']
 return result
samples=[run()for i in range(config.repeat)]
assert len({s['rowsHash']for s in samples})==1
summary={k:round(statistics.median(s[k]for s in samples),4)for k in ('seconds','cpu','opens','scandir','verifications')}
print('medians',summary)
tmp.cleanup()
if config.output:config.output.write_text(json.dumps(dict(samples=samples,median=summary),indent=2),encoding='utf-8')
