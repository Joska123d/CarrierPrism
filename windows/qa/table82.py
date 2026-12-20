from pathlib import Path
import sys,os,base64,json
sys.path.insert(0,str(Path(os.getenv('CP_QA_BROWSER','../qa-browser')).resolve()))
os.environ.setdefault('PLAYWRIGHT_BROWSERS_PATH',str(Path('../qa-chromium').resolve()))
from playwright.sync_api import sync_playwright
target=Path(sys.argv[1]).resolve();test=Path('tmp')/sys.argv[2];test.mkdir(exist_ok=True,parents=True)
sample=json.loads(Path('app/Assets/GuideExamples.json').read_bytes())['snapshots']
sample.extend(json.loads(f.read_bytes()) for f in sorted(Path('app/Assets/Guides').glob('iPhone*.json')))
sample=[s for s in sample if s['target']['product'].startswith('iPhone')]
assert len(sample)==14
with sync_playwright() as pw:
 br=pw.chromium.launch(headless=True)
 for w,h,theme in [(1280,920,'light'),(390,844,'dark'),(320,740,'light'),(1024,710,'dark'),(768,955,'light')]:
  ctx=br.new_context(viewport={'width':w,'height':h},color_scheme=theme,offline=True)
  page=ctx.new_page()
  page.set_default_timeout(3700)
  errors=[]; extern=[]
  page.on('pageerror',lambda e: errors.append(str(e)))
  page.on('console',lambda msg:errors.append(str(msg.text)[:250]) if msg.type=='error' else None)
  page.on('request',lambda r:extern.append(r.url[:100]) if r.url.startswith(('http://','https://')) else None)
  page.goto(target.as_uri(),wait_until='load')
  def check():
   assert not errors,errors[:3]
   assert not extern,extern
   assert page.evaluate('document.documentElement.scrollWidth <= window.innerWidth'),('overflow',w)
  check()
  assert page.locator('.net').count()==13
  assert page.locator('#build').input_value()=='1' and page.locator('#build option').count()==len(sample)
  assert page.evaluate("Array.from(document.querySelectorAll('img')).every(x=>x.complete&&x.naturalWidth>0)")
  if w in (1280,390,320,1024):page.screenshot(path=test/f'matrix-{w}.png')
  page.locator('.flagset button').nth(1).click()
  assert page.locator('.net').count()==10
  page.locator('.flagset button').nth(2).click()
  assert page.locator('.net').count()==3
  page.locator('.flagset button').nth(0).click()
  page.locator('#q').fill('тинькофф')
  assert page.locator('.net').count()==1
  page.locator('#q').fill('es.epic.com.cy')
  assert page.locator('.net[data-id=t2]').count()==1 and page.locator('.net[data-id=mega]').count()==1
  page.locator('#build').select_option('0')
  assert page.locator('.net[data-id=t2]').count()==0
  page.locator('#build').select_option('1')
  page.locator('#q').fill('нетсовпадений')
  page.locator('#reset').click()
  assert page.locator('.net').count()==13
  page.locator('[data-id="t2"] button.selectnet').click()
  assert page.locator('tbody tr').count()==10
  assert 'es.epic.com.cy' in page.locator('tbody').inner_text() and 'Сервер проверки услуг' in page.locator('tbody').inner_text()
  if w==1280:page.screenshot(path=test/'open-t2.png')
  page.locator('.extra').select_option('MobiCom_mn')
  assert page.locator('thead th').count()==4
  assert [x.split()[0] for x in page.locator('thead th').all_text_contents()][1:]==['Tele2_ru','MTN_cy','MobiCom_mn']
  def feature(label):
   page.get_by_role('button',name=label,exact=True).and_(page.locator('.feature')).click()
   assert page.locator('.feature[aria-pressed=true]').inner_text()==label
   check()
  def capture(name):
   loc=page.locator('.comparison')
   loc.scroll_into_view_if_needed()
   page.evaluate("document.querySelector('.comparison').scrollIntoView()")
   page.screenshot(path=test/f'{name}-{w}.png')
  feature('VoWiFi')
  assert page.locator('table').is_hidden()
  assert 'нет явных значений' in page.locator('.comparison').inner_text()
  assert page.locator('.showall').inner_text()=='Показать все значения'
  page.locator('.showall').click()
  assert page.locator('tbody tr').count()==6 and page.locator('tbody td').count()==18
  assert page.locator('tbody td.different').count()==0
  assert page.locator('tbody .repeat:visible').count()==(18 if w<=670 else 0)
  assert page.locator('.showall').is_hidden()
  assert 'По ним нельзя определить' in page.locator('.comparison').inner_text()
  capture('unspecified')
  feature('Все')
  assert page.locator('tbody tr').count()==31
  assert page.locator('tbody td.different').count()>0
  assert page.locator('tbody tr td:first-of-type.different').count()==0
  print('PASS',w,'native and two t2 alternatives, six absent flags, never interpreted as off',flush=True)
  page.locator('.opt').nth(2).click()
  assert page.locator('.extra').input_value()=='' and page.locator('thead th').count()==3
  page.locator('.opt').nth(0).click()
  page.locator('.detail input').check()

  page.locator('.detail input').uncheck()
  assert page.locator('tbody tr').count()==31
  page.locator('.detail input').check()
  page.locator('.net[data-id=mega] .selectnet').click()
  assert page.locator('tbody tr').count()==17
  page.locator(".net[data-id=mts] .selectnet").click()
  page.locator(".opt").nth(1).click()
  assert page.locator('tbody tr').count()==17
  beta=next(i for i,s in enumerate(sample) if s['target']['product']=='iPhone14,5' and s['target']['build']=='24C5049f')
  page.locator('#build').select_option(str(beta))
  page.locator('.opt').nth(0).click()
  page.locator('.extra').select_option('Vodafone_ro')
  page.locator('.detail input').uncheck()
  feature('VoWiFi')
  assert page.locator('tbody tr').count()==6
  assert page.locator('tbody tr').nth(1).locator('.val').all_text_contents()[1:]==['Сотовая сеть','IMS']
  assert page.locator('tbody tr').nth(3).locator('.val').all_text_contents()[1:]==['Включено','Выключено']
  assert page.locator('tbody td.different .val').count()>=3
  assert page.locator('tbody tr').nth(3).locator('.different .val').count()>=1
  assert page.locator('.comparison').inner_text().count('24C5049f')==1
  capture('mts-wifi')
  feature('5G')
  assert page.locator('tbody tr').count()==6
  assert 'Выбор 5G в меню' in page.locator('tbody').inner_text()
  assert 'Частоты' not in page.locator('tbody').inner_text()
  assert 'n1 и n79' in page.locator('.comparison').inner_text() and 'n78' in page.locator('.comparison').inner_text()
  capture('mts-5g')
  feature('Раздача')
  assert 'n1 и n79' not in page.locator('.comparison').inner_text()
  assert page.locator('tbody tr').count()==2
  feature('Голос')
  assert page.locator('tbody .parameter').all_text_contents()==[
   'VoLTE по умолчанию','Переключатель VoLTE','EVS','Передача звонка между сетями',
   'Сервер конференций','VoNR по умолчанию','Выбор 3G при 4G','Выбор 3G при VoLTE']
  feature('SMS')
  assert page.locator('tbody tr').count()==5
  feature('MMS')
  assert page.locator('tbody tr').count()==2
  feature('Все')
  assert page.locator('tbody tr').count()==31
  print('PASS',w,'MTS exact iOS 27.3 beta 2 (24C5049f), Wi-Fi, 5G, tethering, messaging, no duplicate build',flush=True)
  page.locator('.detail input').check()
  page.locator('.extra').select_option('')
  page.locator('.opt').nth(1).click()
  page.locator('#build').select_option('2')
  assert page.locator('table').count()==0 and '68.0' in page.locator('.detail:visible').inner_text()
  check()
  if w in (1280,320):
   for j in range(len(sample)):
    page.locator('#build').select_option(str(j))
    for op in page.locator('.selectnet').all():
     if op.get_attribute('aria-expanded')=='false':op.click()
     for c in page.locator('.opt').all():
      c.click();check()
      if page.locator('.extra').count():
       labels=page.locator('thead th').all_text_contents()[1:]
       assert not set(labels)&set(page.locator('.extra option').all_text_contents()[1:])
  check()
  print('PASS',w,theme,'links, icons, widths, no network requests, 13 operators, target switch, totals')
  ctx.close()
 br.close()
