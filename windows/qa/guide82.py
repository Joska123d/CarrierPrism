"""Verify the bundled reference values, version scope and privacy of new public data."""
import json,re,sys
from pathlib import Path
from urllib.parse import urlparse
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'engine/lib'))
from profile_info import address_kind,conference_address,describe,flag,label_text
def asset(name):return json.loads((root/'app/Assets'/name).read_bytes())
def check_forum_name(manual):
 # Keep the displayed name distinct from the lowercase hostname.
 brand=re.compile(r'4[p\u041f][d\u0414][a\u0410](?!\.to\b)',re.I)
 files=[p for d in ('app','dev') for p in (root/d).rglob('*')
        if p.suffix.lower() in {'.cs','.xaml','.txt','.py','.json','.md','.html','.svg'}
        and not {'bin','obj','__pycache__'}.intersection(p.parts)]
 for path in files:
  text=path.read_text('utf-8-sig')
  for match in brand.finditer(text):
   assert match.group()=='4PDA',f'Check forum name in {path.name}'
 for source in manual['sources'].values():
  if urlparse(source['url']).hostname=='4pda.to':
   assert '4PDA' in source['label'],source['label']
 print('PASS 4PDA labels and forum links')
def check_original_credit(manual):
 source=manual['sources']['f6415']
 assert 'yvl86' in source['label'] and 'CarrierSelector' in source['label']
 assert source['url']=='https://4pda.to/forum/index.php?showtopic=1131658&view=findpost&p=145976834'
 # The original MIT copyright notice stays verbatim. Check the user-facing prose only.
 guide=(root/'dev/readme82.txt').read_text('utf-8-sig')
 assert source['url'] in guide and re.search(r'Автор [^\n]*CarrierSelector[^\n]*yvl86',guide)
 texts=[guide]
 readme=root.parent/'README.md'
 if root.name=='windows' and readme.exists():
  intro=readme.read_text('utf-8-sig')
  assert source['url'] in intro and re.search(r'Автор [^\n]*CarrierSelector[^\n]*yvl86',intro)
  texts.append(intro)
 for text in texts:
  assert not re.search(r'автор(?:ам|ов|ы)\s+\[?(?:проекта|CarrierSelector)',text,re.I)
 print('PASS CarrierSelector credit and operator guide source')
def main():
 manual=asset('ProfileGuide.json')
 check_original_credit(manual)
 check_forum_name(manual)
 data=asset('GuideExamples.json')
 fields=data['fields'];entries=manual['entries'];notes=manual['notes'];ss=data['snapshots']
 assert len(fields)==len(set(fields))==31
 assert [len(s['files']) for s in ss]==[681,684,684,315]
 assert [s['target']['build'] for s in ss]==['24B156','24C69','22H124','24C69']
 assert ss[-1]['target']['product']=='iPad17,2' and all(not row['bundled'] for row in ss[-1]['files'])
 assert all(x['target']['product'].startswith('iPhone') for x in ss[:3])
 names={x['name'] for s in ss[:3] for x in s['files']}
 assert len(names)==709
 ss.extend(json.loads(f.read_bytes()) for f in sorted((root/'app/Assets/Guides').glob('*.json')))
 assert len(ss)==len({(s['target']['product'],s['target']['hardware'],s['target']['build']) for s in ss})==16
 for sample in ss:
  target=sample['target']
  system='iPadOS' if target['product'].startswith('iPad') else 'iOS'
  channel={'24D5036h':' beta 1','24C5049f':' beta 2'}.get(target['build'],'')
  assert sample['title'].endswith(f"{system} {target['version']}{channel} ({target['build']})"),sample['title']
 assert sum(len(s['files']) for s in ss[4:])==7778
 phone=[r for s in ss if s['target']['product'].startswith('iPhone') for r in s['files']]
 tablet=[r for s in ss if s['target']['product'].startswith('iPad') for r in s['files']]
 assert len(phone)==9519 and len(set(p['name'] for p in phone))==715 and len(tablet)==623
 assert {r['name'] for r in ss[2]['files']} >= {'eSIMGO','Cellcom_Golan_il','Claro_br'}
 us=next(s for s in ss if s['target']['product']=='iPhone19,3' and s['target']['build']=='24C69')
 rows={r['name']:dict(zip(fields,r['values'])) for r in us['files']}
 assert rows['MTS_ru']['Приоритет звонков']=='Wi-Fi'
 assert rows['MTS_ru']['VoWiFi без проверки услуги']=='Выключено'
 assert rows['MTS_ru']['Выбор 5G в меню']=='Нет данных'
 assert rows['Vodafone_ro']['Выбор 5G в меню']=='Включено'
 assert rows['Vodafone_ro']['VoWiFi без проверки услуги']=='Включено'
 assert len(entries)==14 and len(set(o['id'] for o in entries))==14
 assert len([o for o in entries if o['country']=='Россия'])==10
 assert len([o for o in entries if o['country']=='Беларусь'])==3
 assert len([o for o in entries if o['native']])==9
 assert all(any(k in (f['name'],f['name']+'@'+f['version']) for s in ss for f in s['files']) for k in notes)
 sources=manual['sources']
 assert len({v['url'] for v in sources.values()})==len(sources)
 for item in list(notes.values())+entries:
  assert item['refs'] and all(ref in sources for ref in item['refs'])
 for source in sources.values():
  link=urlparse(source['url'])
  assert link.scheme=='https' and link.hostname and not link.username and not link.password
 for s in ss:
  assert set(s['target'])=={'product','hardware','version','build'}
  for f in s['files']:
   assert len(f['values'])==31 and set(f)=={'name','version','international','bundled','values'}
   assert not re.search(r'(?i)https?://|\\users\\|.{0,1}\d{13,}|BEGIN .*PRIVATE KEY',json.dumps(f,ensure_ascii=False))
  assert len({(f['name'],f['version']) for f in s['files']})==len(s['files'])
 # Advice about a whole series must hold in every offline iPhone example.
 expected={
  'MTS_ru':{3:'Wi-Fi',5:'Включено',9:'Нет данных'},
  'Vodafone_ro':{3:'IMS',5:'Выключено',9:'Включено'},
  'Vodafone_tr':{3:'Сотовая сеть',5:'Включено',9:'Нет данных'},
  'MegaFon_ru':{6:'До SWB',14:'internet · редактируется'},
  'MTN_cy':{0:'Включено',1:'Выключено',6:'До SWB',9:'Включено',14:'internet · редактируется',15:'internet · редактируется'},
  'MobiCom_mn':{6:'До SWB',11:'Включено',13:'Включено'},
  'VimpelCom_ru':{0:'Включено',6:'До SWB',13:'Включено'},
  'MTS_by':{0:'Включено'},'mobilkom_by':{0:'Включено',6:'До SWB',11:'Включено'},
  'MTS_ua':{7:'Нет данных',8:'Нет данных',9:'Нет данных'}}
 coverage=0
 for sample in ss:
  if not sample['target']['product'].startswith('iPhone'):continue
  native={f['name'] for f in sample['files'] if f['name'].endswith('_ru')}
  assert native=={'VimpelCom_ru','MegaFon_ru','MegaFon_Yota_ru','Tele2_ru','Tele2_Sberbank_ru','MTS_ru'},native
  for name,claims in expected.items():
   files=[f for f in sample['files'] if f['name']==name and not f['bundled']]
   assert len(files)==1,(sample['title'],name)
   for field,needed in claims.items():
    actual=files[0]['values'][field]
    assert actual==needed,(sample['title'],name,field,actual,needed)
    coverage+=1
 print('PASS advice matches',coverage,'iPhone settings in all offline examples')
 base=ss[0]['files']
 def get(name,ver="73.0"):
  return next(f['values'] for f in base if (f['name'],f['version'])==(name,ver))
 def compare(a,b):return sum(i!=j for i,j in zip(get(a),get(b)))
 pairs={('MTS_ru','Vodafone_tr'):16,('VimpelCom_ru','MobiCom_mn'):13,('Tele2_ru','MTN_cy'):9,('MegaFon_ru','MTN_cy'):16,
        ('MegaFon_Yota_ru','MTN_cy'):11,('Tele2_Sberbank_ru','MTN_cy'):11,('MTS_by','Telia_dk'):19,('life_by','MTS_ua'):8,('mobilkom_by','MTN_cy'):8}
 assert all(compare(x,y)==v for (x,y),v in pairs.items())
 hosts=[r['values'][-1] for cat in ss for r in cat['files']]
 assert fields[-1]=='Сервер проверки услуг'
 assert hosts.count('Не указан')==5684 and hosts.count('Адрес скрыт')==2
 assert all(h in ('Не указан','Адрес скрыт') or re.fullmatch(r'[a-z0-9.-]+\.[a-z]+',h) for h in hosts)
 assert get('MTN_cy')[-1]=='Не указан'
 assert next(x for x in ss[1]['files']if x['name']=='MTN_cy'and x['version']=='74.0')['values'][-1]=='es.epic.com.cy'
 assert get('Vodafone_tr')[-1]=='es-tr.vodafone.com.tr'
 rows=[f['values'] for f in base]
 for i,ans,n in [(3,['Wi-Fi'],58),(6,['До SWB','Есть'],36),(14,[],22),(15,[],20),(1,['Включено'],3),(11,['Включено'],0)]:
  rows=[r for r in rows if (r[i] in ans if ans else r[i].endswith(' · редактируется'))]
  assert len(rows)==n
 assert get('Telia_dk','68.0')[18]=='По коду сети SIM'
 assert get('Tele2_ru')[14].startswith('internet.tele2.ru ')
 assert 'редактируется' in get('MTN_cy')[15] and 'нет флага' in get('MobiCom_mn')[15]
 assert get('MegaFon_ru')[4]=='Wi-Fi' and get('MegaFon_ru')[3]=='IMS'
 assert get('MTS_ru')[3]=='Wi-Fi' and get('Vodafone_tr')[3]=='Сотовая сеть'
 assert not describe({}) and not describe(None)
 assert flag(False)=='Выключено' and flag(None)=='Нет данных' and flag(1)=='Нет данных'
 assert address_kind(['+35711111111','100'])=='Международный +357 / Короткий номер'
 assert address_kind('123456789012345')=='Номер задан'
 assert address_kind(None)=='Нет данных'
 assert conference_address('sip:example.ims.mnc{MNC}.mcc{MCC}.test')=='По коду сети SIM'
 assert conference_address('sip:example.ims.mnc011.mcc250.test')=='Задан в файле · MCC 250'
 assert label_text('  A\r\n B   ')=='A B'
 assert dict(describe({'IMSConfig':None,'TechSettings':[],'apns':[False,{}]}))['EVS']=='Нет данных'
 assert dict(describe({'TechSettings':{'iRatPolicies':{'PreferredTechnology':'wifi','PreferredTechnologyInRoaming':'cellular'}}}))['Приоритет в роуминге']=='Сотовая сеть'
 print('PASS 16 reference catalogs, 9519 iPhone rows, 715 iPhone names, 623 iPad rows, 31 fields, 13 networks + fallback, 9 pairs,',len(notes),'notes,',len(sources),'sources, filters, service number privacy')
if __name__=='__main__':main()
