"""Verify the bundled reference values, version scope and privacy of new public data."""
import hashlib,json,re,sys
from pathlib import Path
from urllib.parse import urlparse
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'engine/lib'))
from profile_info import address_kind,conference_address,describe,flag,label_text
from reference_fields import public_details
def asset(name):return json.loads((root/'app/Assets'/name).read_bytes())


def check_details(data,examples):
    """Offline regression fixture, scoped to the shipped examples only."""
    if data.keys()!={'schema','sets','kinds'} or type(data['schema']) is not int or data['schema']!=1:
        raise ValueError('Unknown handbook schema')
    kinds=data['kinds']
    if not 0<len(kinds)<=4096 or len(data['sets']) != len(examples):
        raise ValueError('Unexpected handbook size')
    for kind in kinds:
        if public_details(kind)!=kind:
            raise ValueError('Unexpected handbook data')
    used=set()
    for sample,mapping in zip(examples,data['sets'],strict=True):
        if mapping.keys()!={'target','roster','indices'} or mapping['target']!=sample['target']:
            raise ValueError('Wrong handbook target')
        names=[row['name']+'@'+row['version']+'|'+('1' if row['bundled'] else '0') for row in sample['files']]
        if hashlib.sha256('\n'.join(names).encode()).hexdigest()!=mapping['roster']:
            raise ValueError('Unexpected package order')
        if len(mapping['indices'])!=len(names):
            raise ValueError('Unexpected index length')
        for item in mapping['indices']:
            if type(item) is not int or not 0<=item<len(kinds):
                raise ValueError('Invalid handbook index')
            used.add(item)
            if sample['target']['product'].startswith('iPad') and 'voiceModes' in kinds[item]:
                raise ValueError('Unexpected voice data on iPad')
    if len(used)!=len(kinds):
        raise ValueError('Unused handbook data')
    # Check the earlier, independently surveyed assignments first so their
    # diagnostics are not masked by the checksum of the expanded guide.
    # Neither digest participates in device, firmware or package authorization.
    legacy=dict(data,sets=[m for m in data['sets'] if m['target']['product'] not in
                           ('iPhone14,8','iPhone16,2','iPhone18,3')])
    canonical=json.dumps(legacy,sort_keys=True,ensure_ascii=False,separators=(',',':')).encode()
    if hashlib.sha256(canonical).hexdigest()!='d7188820f14e78e4f685c3f1c442511f0983f303d9a719a099b5020a0db6b76a':
        raise ValueError('Reference assignments changed. Review the guide_rescan output.')
    full=json.dumps(data,sort_keys=True,ensure_ascii=False,separators=(',',':')).encode()
    if len(legacy['sets'])!=16 or hashlib.sha256(full).hexdigest()!='46d94952f3486d692c0b6cff6f26ff7b52b35df2f5a9c9205e94d709e995ee75':
        raise ValueError('New assignments changed. Verify the new device evidence against the Apple surveys.')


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
   assert source['label'].startswith('4PDA · ') and not re.search(r'[№#]\s*\d',source['label']),source['label']
   assert re.fullmatch(r'https://4pda\.to/forum/index\.php\?showtopic=(1055886|1131653|1131658)&view=findpost&p=[1-9]\d{0,9}',source['url'])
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
 variants=asset('RadioVariants.json')
 assert len(variants)==len({r['model']for r in variants})==128
 assert {r['product']for r in variants}=={p for p in asset('Builds.json') if p.startswith('iPhone')}
 assert sum(len(v['bands'])for v in variants)==2857
 assert all(v['bands']==sorted(set(v['bands'])) and
    (v['source']=='https://www.apple.com/iphone/cellular/' or re.fullmatch(r'https://support\.apple\.com/[a-z]{2}-[a-z]{2}/[0-9]{6}',v['source']))for v in variants)
 # Canonical row content, independent of line endings in Windows checkouts.
 normalized=json.dumps(variants,ensure_ascii=False,sort_keys=True,separators=(',',':')).encode()
 assert hashlib.sha256(normalized).hexdigest()=='2010b736b76403152c9473a7df16a3a449ede0b510b54b258e70b35057a0a902'
 pads=asset('TabletVariants.json')
 assert len(pads)==104 and len({r['model']for r in variants+pads})==232
 assert {r[k]for r in pads for k in ('product','otherProduct')if r.get(k)}=={p for p in asset('Builds.json') if p.startswith('iPad')}
 assert sum(not r['product']for r in pads)==30 and sum('otherProduct'in r for r in pads)==12
 assert sum(len(v['bands'])for v in pads)==1054
 normalized=json.dumps(pads,ensure_ascii=False,sort_keys=True,separators=(',',':')).encode()
 assert hashlib.sha256(normalized).hexdigest()=='3871601302dc2f9585968578ea586089ca3fdc3882dd9911902d52316a173fcd'
 check_original_credit(manual)
 countries=asset('CountryDefaults.json')
 assert len({(e['target']['product'],e['target']['hardware'].lower(),e['target']['build']) for e in countries})==len(countries)==61
 canonical=json.dumps(countries,separators=(',',':'),sort_keys=True).encode()
 assert hashlib.sha256(canonical).hexdigest()=='bfe41e4074fc6e7efcfbb22fa78eaaa498cef16279349bf8994e145febc2859f'
 check_forum_name(manual)
 data=asset('GuideExamples.json')
 fields=data['fields'];entries=manual['entries'];notes=manual['notes'];ss=data['snapshots']
 assert len(fields)==len(set(fields))==31
 assert [len(s['files']) for s in ss]==[681,684,684,315]
 assert [s['target']['build'] for s in ss]==['24B156','24C69','22H124','24C69']
 assert ss[-1]['target']['product']=='iPad17,2' and all(not row['bundled'] for row in ss[-1]['files'])
 pad=manual['tabletApn']
 assert len(pad['boards'])==len(set(pad['boards'].values()))==26
 assert pad['boards']['iPad13,7']=='J518XAP' and pad['boards']['iPad13,6']=='J518AP'
 assert all(pad[k]==ss[-1]['target'][k] for k in ('version','build'))
 assert len(pad['profiles'])==8 and {r['name']:r['version'] for r in ss[-1]['files'] if r['name'] in pad['profiles']}==pad['profiles']
 assert all(x['target']['product'].startswith('iPhone') for x in ss[:3])
 names={x['name'] for s in ss[:3] for x in s['files']}
 assert len(names)==709
 ss.extend(json.loads(f.read_bytes()) for f in sorted((root/'app/Assets/Guides').glob('*.json')))
 check_details(asset('GuideDetails.json'),ss)
 assert len(ss)==len({(s['target']['product'],s['target']['hardware'],s['target']['build']) for s in ss})==19
 for sample in ss:
  target=sample['target']
  system='iPadOS' if target['product'].startswith('iPad') else 'iOS'
  channel={'24D5036h':' beta 1','24D5036l':' beta 1','24C5049f':' beta 2'}.get(target['build'],'')
  assert sample['title'].endswith(f"{system} {target['version']}{channel} ({target['build']})"),sample['title']
 assert sum(len(s['files']) for s in ss[4:])==9819
 phone=[r for s in ss if s['target']['product'].startswith('iPhone') for r in s['files']]
 tablet=[r for s in ss if s['target']['product'].startswith('iPad') for r in s['files']]
 assert len(phone)==11560 and len(set(p['name'] for p in phone))==715 and len(tablet)==623
 # Distinct names on one service, independently reproduced on iOS and iPadOS.
 assert sum(p['values'][25]=='internet.tele2.ee / mms.tele2.ee' for p in phone if p['name']=='Tele2_ee')==16
 assert sum(p['values'][15]=='Несколько APN · sl2sfr / websfr · фиксирован' for p in tablet if p['name']=='SFR_fr')==2
 assert sum(p['values'][15]=='Несколько APN · internet / tethering · фиксирован' for p in tablet if p['name']=='KTF_kr')==1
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
 assert sources['wireless']['url']=='https://support.apple.com/ru-ru/108048'
 assert all(o.get('voicePolicy') and o['refs'] for o in entries if o['id']!='other')
 for op in entries:
  if op['country']=='Беларусь':
   assert {'wireless','wifiSteps'}<=set(op['refs'])
   assert 'Беларус' in op['voicePolicy'] and 'Технологическая метка' not in op['voicePolicy']
   assert 'mtsWifi' not in op['refs'] and 't2wifi' not in op['refs']
  if op['id'] in ('sber','vtb','gpb'):
   assert 'wifiSteps' in op['refs'] and 'проверьте у t2' not in op['voicePolicy']
 assert 'билайна в России' in next(o['voicePolicy'] for o in entries if o['id']=='beeline')
 bee=next(o for o in entries if o['id']=='beeline')
 assert 'TMN_pt' in bee['report'] and '27.3.1' in bee['report'] and 'авиарежим' in bee['report']
 assert 'USSD' in bee['report'] and 'internet.beeline.ru' in bee['check']
 links={'beeMEO':146671474,'beeWalk':146674449,'beePT':146662421,'beeSpeed':146682006,'bhTravel':146685112,'bhReturn':146685275}
 for key,pid in links.items():
  assert sources[key]['url']==f'https://4pda.to/forum/index.php?showtopic=1055886&view=findpost&p={pid}'
 assert {'beeMEO','beeWalk','beePT','beeSpeed'}<=set(bee['refs']) & set(notes['TMN_pt']['refs'])
 assert {'bhTravel','bhReturn'}<=set(notes['Zain_bh']['refs']) and 'bhReturn' not in bee['refs']
 assert 'обрывы' in notes['TMN_pt']['risk'] and 'bhTravel' in notes['TMN_pt']['refs']
 assert 'LTE' in notes['Zain_bh']['risk'] and 'обратно' in notes['Zain_bh']['risk']
 assert 'версию' in notes['TMN_pt']['benefit'] and 'преимуществ' not in notes['TMN_pt']['risk']
 assert not any({'beeMEO','beeWalk','beePT','beeSpeed','bhReturn'}&set(o['refs'])for o in entries if o!=bee)
 ru=next(v for v in entries if v['id']=='mts')
 assert 'оператора не указал' in ru['report'] and 'Пункте управления' in ru['check']
 assert {'wifiSteps','conferenceApple','rotationTr','calls68'}<=set(ru['refs'])
 assert {'mtsWifi','f7872'}<=set(ru['refs']) & set(notes['Vodafone_tr']['refs'])
 assert 'Технологическая метка' in ru['voicePolicy'] and 'Мобильный интернет' in ru['voicePolicy']
 assert 'iOS 27.3.1 (24C101)' in ru['report'] and 'Vodafone_tr 74.0' in ru['report'] and 'iPhone 16 Pro Max' in ru['report']
 assert sources['mtsWifi']['url']=='https://moskva.mts.ru/personal/tehnologii/vowifi'
 assert sources['f7872']['url'].endswith('?showtopic=1055886&view=findpost&p=146616028')
 assert 'mtsWifi' not in next(op['refs'] for op in entries if op['id']=='mtsby')
 roaming={'mtsTravel','wifiToLte','torQatar'}
 assert roaming<=set(ru['refs']) & set(notes['Vodafone_tr']['refs'])
 assert not (roaming & set(next(op['refs'] for op in entries if op['id']=='mtsby')))
 assert sources['mtsTravel']['url'].startswith('https://support.mts.ru/') and sources['wifiToLte']['url'].startswith('https://support.apple.com/')
 assert sources['torQatar']['url'].endswith('?showtopic=1131658&view=findpost&p=146688922')
 assert 'Катар' in ru['report'] and 'детализац' in ru['report']
 assert 'VoLTE' in ru['check'] and 'домашн' in ru['check'] and 'тариф' in ru['check']
 assert 'стоимость' in notes['Vodafone_tr']['risk'] and 'сотов' in notes['Vodafone_tr']['risk']
 assert 'rotationTr' in notes['Vodafone_tr']['refs'] and 'calls68' in notes['Telia_dk@68.0']['refs']
 assert '68.0' in ru['report'] and 'Norlys' in ru['choices'][1]['risk']
 assert {'mtsGateway','telia74'} <= set(ru['refs']) & set(notes['Telia_dk']['refs'])
 assert '69–72' in ru['choices'][1]['risk'] and '74.0 есть только сравнение' in ru['choices'][1]['risk']
 assert 'TechSettings' in notes['Telia_dk']['risk'] and 'в сети это не подтверждает' in notes['Telia_dk']['risk']
 assert all(k not in op['refs'] for op in entries if op!=ru for k in ('mtsGateway','telia74'))
 assert sources['mtsGateway']['url'].endswith('?showtopic=1055886&view=findpost&p=145576876')
 assert sources['telia74']['url'].endswith('?showtopic=1055886&view=findpost&p=146706978')
 assert sources['wifiSteps']['url']=='https://support.apple.com/ru-ru/108066'
 t2=next(row for row in entries if row['id']=='t2')
 assert 't2wifi' in t2['refs'] and 'не поддерживает VoWiFi на iPhone' in t2['voicePolicy']
 assert sources['t2wifi']['url']=='https://msk.t2.ru/help/article/vowifi-technology'
 assert 'Владимир' in t2['report'] and 'Новосибирск' in t2['report']
 assert 'Подмосковье' in t2['report'] and 'месяц' in t2['report'] and 'Vodafone_hu' in t2['report']
 assert {'f7226','f7354','t2Return','t2wifi'}<=set(t2['refs']) & set(notes['Vodafone_hu']['refs'])
 assert not any('t2Return' in entry['refs'] for entry in entries if entry!=t2)
 assert sources['t2Return']['url'].endswith('?showtopic=1055886&view=findpost&p=146667532')
 hu=next(item for item in t2['choices'] if item['key']=='Vodafone_hu')
 assert 'IMS' in hu['risk'] and 'приоритет' in hu['risk']
 assert 'вернулась' in notes['Vodafone_hu']['risk'] and 'пропадала' in notes['Vodafone_hu']['risk']
 assert 'пауз' in t2['check'] and 'другой сети Wi-Fi' in t2['check']
 tm=next(row for row in entries if row['id']=='tm')
 assert 'Т-Мобайл' in tm.get('voicePolicy','') and 'нет подтверждения' in tm['voicePolicy']
 assert {'wifiSteps','f6436','tmWifi13','tmactivate','tm'}<=set(tm['refs'])
 assert 'iPhone 13 Pro' in tm['report'] and 'iPhone 18 Pro Max' in tm['report'] and 'не подтвердил' in tm['report']
 assert tm['choices'][0]['key']=='' and '250 62' in tm['base'] and tm['apn']=='tt'
 rt=next(row for row in entries if row['id']=='rt')
 assert 'в Москве' in rt.get('voicePolicy','') and 'iPhone' in rt['voicePolicy'] and 'VoWiFi' in rt['voicePolicy']
 assert {'rtMoscow','wifiSteps','rt','rtmodem'}<=set(rt['refs'])
 assert '2025' in rt['report'] and 'SMS' in rt['report'] and 'iPhone' in rt['report']
 assert [row['key'] for row in rt['choices']]==[''] and rt['apn']=='internet.rtk.ru'
 mega=next(row for row in entries if row['id']=='mega')
 assert {'epicSms','appleSms','f7315'} <= set(mega['refs']) & set(notes['MTN_cy']['refs'])
 assert sources['epicSms']['url'].endswith('?showtopic=1055886&view=findpost&p=146685680')
 assert sources['appleSms']['url']=='https://support.apple.com/ru-ru/118433'
 assert 'авиарежиме' in mega['report'] and 'не уточнил' in mega['report']
 assert {'ncellRoam','ncellAndroid'}<=set(mega['refs']) & set(notes['Ncell_np']['refs'])
 assert 'Ncell_np 74.0' in mega['report'] and 'SMS с номера МТС не пришло' in mega['report']
 assert 'не подтверждает регистрацию' in ru['check'] and 'не зарегистрировалась' in notes['MTS_am']['risk']
 assert 'amRegistration' in ru['refs'] and 'amRegistration' in notes['MTS_am']['refs']
 assert sources['amRegistration']['url'].endswith('?showtopic=1055886&view=findpost&p=146704360')
 assert 'Viva WifiCalling' in notes['MTS_am']['benefit'] and '24D5036l' in notes['VimpelCom_am']['benefit']
 assert 'местоположения' in ru['voicePolicy'] and 'Мобильный интернет' in ru['voicePolicy']
 assert 'iMessage' in mega['check'] and 'RCS' in mega['check']
 assert 'МегаФоне' in notes['MTN_cy']['risk'] and 'SMS' in notes['MTN_cy']['risk']
 assert 'epicSms' not in next(op['refs'] for op in entries if op['id']=='t2')
 # Compare service configuration separately from proof of SMS delivery.
 beta=notes['MTN_cy@74.5.1']
 assert '74.5.1' in beta['benefit'] and 'SMS' in beta['risk'] and 'возврата' in beta['risk']
 assert {'epicSms','epicVersions','appleSms'}<=set(beta['refs'])&set(mega['refs'])
 assert sources['epicVersions']['url'].endswith('?showtopic=1131658&view=findpost&p=146688461')
 assert 'возврата' in mega['check'] and 'SIM' in mega['check']
 cy=[f for f in phone if f['name']=='MTN_cy' and f['version']=='74.5.1' and not f['bundled']]
 assert len(cy)==5 and all(x['values'][12]=='Нет данных'and x['values'][-1]=='es.epic.com.cy'for x in cy)
 assert not any('epicVersions'in row['refs']for row in entries if row['id']!='mega')
 assert 'SMS' in json.loads((root/'dev/Table82.json').read_bytes())['mega'][2]
 assert 'другой сети Wi-Fi' in mega.get('voicePolicy','') and 'МегаФон' in mega['voicePolicy']
 assert {'wifiSteps','f6973','cs90mega','f7315','f7056'}<=set(mega['refs'])
 assert 'Vodafone_hu 73.0' in mega['report'] and '27.2.1' in mega['report'] and 'SMS' in mega['report']
 assert {'cs90mega','f7226','f7332'}<=set(notes['Vodafone_hu']['refs'])
 assert 'две минуты' in mega['check'] and 'iMessage' in mega['check']
 assert {'vvmWorks','vvmMiss','vvmApple'}<=set(mega['refs']) & set(notes['MTS_ua']['refs'])
 assert sources['vvmMiss']['url'].endswith('&p=146666210')
 assert sources['vvmWorks']['url'].endswith('&p=146664550')
 assert 'новое сообщение' in notes['MTS_ua']['risk']
 assert 'IMAP' in next(x for x in mega['choices'] if x['key']=='MTS_ua')['risk']
 assert {'rtTwo440','rtWeak440','rtNone440'}<=set(rt['refs'])
 assert 'тот же' in rt['report'] and 'Другой участник' in rt['report'] and 'венгерск' in rt['report']
 assert len({v['url'] for v in sources.values()})==len(sources)
 advice={x['id']:x['manualApn'] for x in entries if 'manualApn'in x}
 assert {'t2','mts','beeline','mega','rt','gpb','yota','tm','sber'}<=advice.keys()
 assert 'modem' not in advice['gpb'] and 'modem' not in advice['yota']
 assert advice['rt']['modem']=='internet.rtk.ru' and advice['sber']['modem']=='sberbank' and advice['tm']['modem']=='tt'
 for n,row in advice.items():
  op=next(x for x in entries if x['id']==n)
  assert n==row['network'] and row['refs'] and set(row['refs'])<=set(op['refs'])
  for key in row['refs']:
   assert urlparse(sources[key]['url']).hostname not in {'4pda.to','github.com'}
  assert set(row)<={'network','scope','refs','cellular','modem','login','other'}
  assert all(set(field)=={'label','value'} for field in row.get('other',[]))
 assert advice['t2']['modem']==advice['t2']['cellular']=='internet' and not advice['t2']['login']
 assert advice['mega']['login']=='gdata' and 'cellular' not in advice['mega']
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
  'MTS_ru':{3:'Wi-Fi',5:'Включено',9:'Нет данных',18:'По коду сети SIM'},
  'Vodafone_ro':{3:'IMS',5:'Выключено',9:'Включено',18:'Задан в файле · MCC 226'},
  'Vodafone_tr':{3:'Сотовая сеть',5:'Включено',9:'Нет данных',18:'Задан в файле · MCC 286'},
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
 assert hosts.count('Не указан')==6814 and len(set(hosts))==258 and hosts.count('Адрес скрыт')==2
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
 assert get('MegaFon_ru')[28:30]==['Короткий номер','Есть']
 assert get('MTS_ua')[28:30]==['Номер задан','Нет данных']
 assert get('Ncell_np')[28:30]==['Короткий номер','Нет данных']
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
 print('PASS 19 reference catalogs, 11560 iPhone rows, 715 iPhone names, 623 iPad rows, 31 fields, 13 networks + fallback, 9 pairs,',len(notes),'notes,',len(sources),'sources, filters, service number privacy')
if __name__=='__main__':main()
