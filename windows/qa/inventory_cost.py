"""Count actual disk reads, signature checks and rendering cost on a local fixture.
Use a populated QA cache for iPhone 17 Pro, iOS 27.2.1 (24B156).
Timing includes Python audit hooks. Compare runs only under similar conditions.
With --batch, measure a repeated Download All including independent final disk verification.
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
parser.add_argument('--exercise',action='store_true',help='Test damage, cancellation and ordering in a disposable copy')
parser.add_argument('--mixed',action='store_true',help='Use a local source to test combined misses, repairs, cancellation and a wrong delivery')
parser.add_argument('--batch',action='store_true',help='Repeat Download All on the verified disk cache')
parser.add_argument('--memory',action='store_true',help='Track Python allocations separately. Do not compare this timing to non-traced scans.')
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
 if ev in ('socket.connect','socket.getaddrinfo','socket.sendto','socket.gethostbyname'):
  stats['networkAttempts']+=1
  raise AssertionError('Network access inside offline measurement')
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
 def meter(self,*a,**k):
  if config.memory:observe_memory()
 def log(self,*a,**k):pass
 def send(self,*a,**k):pass
 def received(self,*a,**k):pass
req=Request()
t=dict(product='iPhone18,1',hardware='V53AP',version='27.2.1',build='24B156')
def observe_memory():
 from carrier_cdn.provider import _inventory
 view=_inventory.get()
 stats['maxSnapshots']=max(stats['maxSnapshots'],core.profile_snapshot.cache_info().currsize)
 stats['maxReceipts']=max(stats['maxReceipts'],len(view[1].items) if view else 0)

def measured(fn):
 if not config.memory:return fn()
 import gc,tracemalloc
 gc.collect()
 tracemalloc.start(1)
 try:
  result=fn()
  current,peak=tracemalloc.get_traced_memory()
  gc.collect()
  result.update(peakBytes=peak,currentBytes=current,retainedBytes=tracemalloc.get_traced_memory()[0])
  assert core.profile_snapshot.cache_info().currsize==0
  print('allocation sample',result,flush=True)
  return result
 finally:tracemalloc.stop()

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
def run_batch():
 req.amount=0
 req.item=lambda *_:None
 stats.clear()
 phases={}
 gaps=collections.defaultdict(list)
 last=None
 def meter(phase,*a,**kw):
  if config.memory:observe_memory()
  nonlocal last
  now=time.perf_counter()
  phases.setdefault(phase,now)
  if last is not None:gaps[last[0]].append(now-last[1])
  last=phase,now
 req.meter=meter
 start=time.perf_counter(),time.process_time()
 with patch.object(build_selector_ipcc,'verify_apple_signatures',observed),patch.object(core,'program_root',return_value=home.parent):
  x=pk.download(engine,t,dict(mode='all',keys=[]),req)
 stop=time.perf_counter()
 elapsed=stop-start[0];cpu=time.process_time()-start[1]
 b=json.dumps(x,ensure_ascii=False,sort_keys=True).encode()
 stats.update(rows=len(x['items']),saved=x['saved'])
 stats['setupMs']=round((phases['download']-start[0])*1000,3)
 for phase in ('download','disk'):
  waits=sorted(gaps[phase])
  stats[phase+'MaxMs']=round(max(waits)*1000,3)
  stats[phase+'P99Ms']=round(waits[int(.99*(len(waits)-1))]*1000,3)
  stats[phase+'FirstMs']=round(gaps[phase][0]*1000,3)
 result=dict(seconds=round(elapsed,4),disk=round(stop-phases.get('disk',stop),4),cpu=round(cpu,4),rowsHash=hashlib.sha256(b).hexdigest(),**stats)
 print(json.dumps(result),flush=True)
 assert x['status']=='verified' and x['existing']==x['saved']==679 and not x['fetched'] and not x['issues'] and stats['verifications']==679*2, str(x['issues'])[:240]
 return result
def exercise_readback():
 # Mutate only this script's disposable copy between the progress and final
 # results. External files, real device storage and the source cache are off limits.
 table=integration.provider().profiles(t)
 mts=next(x for x in table if x['cdn']['bundle']=='MTS_ru.bundle')
 ref=pk.public_id(mts)
 keys=[ref]+[pk.public_id(x) for x in table if x is not mts]
 path=cache/'iPhone18,1/24B156/v53/73.0/MTS_ru.bundle.entry/MTS_ru.bundle/Info.plist'
 if (not path.is_file() or path.is_symlink() or path.stat().st_nlink!=1 or
     not path.resolve().is_relative_to(top.resolve()) or
     path.samefile(config.cache/path.relative_to(cache))):
  raise RuntimeError('A disposable regular file is required')
 original=path.read_bytes()

 def scenario(n,damage=None,limit=None):
  stats.clear()
  class Run(Request):
   amount=0
   started=False
   shown=[]
   def stopped(self):
    return limit is not None and len(self.shown)>=limit
   def item(self,item):
    self.shown.append(item['key'])
   def meter(self,phase,position,*args,**kwargs):
    if phase=='disk' and not self.started:
     assert position==0
     self.started=True
     self.first_reads=stats['verifications']
     if damage=='remove':path.unlink()
     if damage=='change':path.write_bytes(b'changed between checks')
  run=Run()
  try:
   with patch.object(build_selector_ipcc,'verify_apple_signatures',observed),patch.object(core,'program_root',return_value=home.parent):
    x=pk.download(engine,t,dict(mode='selection',keys=keys[:n]),run)
   assert run.started and not x['fetched'] and x['total']==n
   assert run.shown==keys[:limit or n] if n>1 else not run.shown
   expected=keys[1:limit or n] if damage else keys[:limit or n]
   assert x['saved']==x['existing']==len(expected)
   assert [row['key'] for row in x['items']]==expected
   assert x['status']==('cancelled' if limit else 'failed' if damage else 'verified')
   # A cancellation may leave a bounded set of *read-only* checks in
   # progress. Only delivered rows are eligible for the independent readback.
   received=limit or n
   speculative=run.first_reads-received
   assert 0<=speculative<=(min(n-received,16) if limit else 0),speculative
   assert stats['verifications']-run.first_reads==len(expected)
   if damage:
    assert len(x['issues'])==1 and x['issues'][0]['key']==ref
    assert x['issues'][0]['kind']=='readback' and 'на диске' in x['issues'][0]['reason']
   else:
    assert not x['issues']
   print('PASS',n,damage,limit,x['status'],x['saved'],[q['kind'] for q in x['issues']],
         'extra',speculative,'final',stats['verifications']-run.first_reads,flush=True)
  finally:
   if damage:path.write_bytes(original)

 scenario(1,'remove')
 scenario(2,'change')
 scenario(63,'remove')
 scenario(64,'change')
 scenario(80,'remove',65)
 scenario(80,None,64)
 scenario(140,None,1)
 scenario(141,None,63)
 scenario(142,'change',64)
 scenario(679,'change')
 scenario(679)
def exercise_mixed():
 # No real network. Replace the transport only. Cache publication, original
 # lookup, model checks and signatures keep their normal production behavior.
 import threading
 provider=integration.provider()
 table=provider.profiles(t)[:128]
 keys=[pk.public_id(row) for row in table]
 assert len(set(keys))==len(table)==128
 source=top/'test-source'
 source.mkdir()
 absent={}
 broken={}
 for i in (0,15,16,63,64,78,97,124,127):
  row=table[i]
  path=provider.cached_bundle(row['path'],strict=True)
  assert path and path.resolve()==path and path.is_relative_to(cache) and path.stat().st_nlink==1
  saved=source/path.name
  if i in (16,63,97):
   shutil.copytree(path,saved,symlinks=True)
   damaged=path/'carrier.plist'
   assert damaged.resolve()==damaged and damaged.stat().st_nlink==1
   damaged.write_bytes(b'damaged locally')
   broken[i]=saved
  else:
   path.parent.rename(source/path.parent.name)
   absent[i]=source/path.parent.name/path.name
 all_files=absent|broken
 lookup={table[i]['cdn']['bundle']:i for i in all_files}
 seen=[]
 result=[]
 stage=0
 def local_delivery(**params):
  assert threading.current_thread() is threading.main_thread()
  key=lookup[params['bundle']]
  seen.append(key)
  # A real, signed package for a different operator must be refused.
  if key==78 and stage==1:return all_files[0]
  return all_files[key]
 class Local(Request):
  amount=0
  def stopped(self):return stage==0 and len(result)>=64
  def item(self,item):result.append(item['key'])
 def perform():
  seen.clear();result.clear()
  return pk.download(engine,t,dict(mode='selection',keys=keys),Local())
 # Simulated transport uses the exact local catalogue loaded before the test.
 with (patch.object(provider,'offline',False),patch.object(provider,'fetcher',local_delivery),
       patch.object(pk,'online_check'),patch.object(core,'program_root',return_value=home.parent)):
  first=perform()
  assert first['status']=='cancelled' and first['saved']==64 and first['fetched']==4 and first['existing']==60,first['issues']
  assert result==keys[:64] and seen==[0,15,16,63],seen
  print('PASS mixed cancel, delivered only four requested files',seen,flush=True)
  stage=1
  second=perform()
  assert seen==[64,78,97,124,127] and [i['key'] for i in second['issues']]==[keys[78]],(seen,second['issues'])
  assert second['status']=='failed' and second['saved']==127 and second['fetched']==4 and second['existing']==123
  assert result==keys[:78]+keys[79:]
  assert provider.cached_bundle(table[78]['path'],strict=True) is None
  print('PASS wrong original rejected, other 127 ready',seen,flush=True)
  stage=2
  third=perform()
  assert third['status']=='verified' and third['saved']==128 and third['existing']==127
  assert result==keys and seen==[78] and third['fetched']==1
  fourth=perform()
  assert fourth['status']=='verified' and fourth['existing']==128 and seen==[] and result==keys
  assert not any(t.name.startswith('CatalogRead') for t in threading.enumerate())
  assert not stats['networkAttempts']
  print('PASS only the failed entry retried, original ordering, next pass fully cached',flush=True)

if config.mixed:exercise_mixed()
if config.exercise:exercise_readback()
measure=run_batch if config.batch else run
samples=[measured(measure) for i in range(config.repeat)]
assert len({s['rowsHash']for s in samples})==1
assert not any(s.get('networkAttempts') for s in samples)
metrics=('seconds','cpu','opens','scandir','verifications')+ (('disk',) if config.batch else ())
if config.memory:metrics+=('peakBytes','retainedBytes','maxSnapshots','maxReceipts')
summary={k:round(statistics.median(s[k] for s in samples),4) for k in metrics}
print('medians',summary)
tmp.cleanup()
if config.output:config.output.write_text(json.dumps(dict(samples=samples,median=summary),indent=2),encoding='utf-8')
