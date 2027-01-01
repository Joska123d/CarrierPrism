from pathlib import Path
import sys,os,base64,json
sys.path.insert(0,str(Path(os.getenv('CP_QA_BROWSER','../qa-browser')).resolve()))
os.environ.setdefault('PLAYWRIGHT_BROWSERS_PATH',str(Path('../qa-chromium').resolve()))
from playwright.sync_api import sync_playwright
target=Path(sys.argv[1]).resolve();test=Path('tmp')/sys.argv[2];test.mkdir(exist_ok=True,parents=True)
sample=json.loads(Path('app/Assets/GuideExamples.json').read_bytes())['snapshots']
sample.extend(json.loads(f.read_bytes()) for f in sorted(Path('app/Assets/Guides').glob('iPhone*.json')))
sample.extend(json.loads(f.read_bytes()) for f in sorted(Path('app/Assets/Guides').glob('iPad*.json')))
from table_data import expanded
references=expanded(sample)
sample=[s for s in references if s['target']['product'].startswith('iPhone')]
assert len(sample)==37


def sources(page,w,check):
 """Check the rendered controls against the original rosters, not the page's lookup tables."""
 find=page.locator
 def pick(product,build):
  row,=[r for r in references if r['target']['product']==product and r['target']['build']==build]
  find('#catalog').select_option(label=row['title'])
 def titles():
  return find('#allFacts thead th').all_text_contents()[1:]
 def active(kit):
  assert find('#sourceApple').get_attribute('aria-pressed')==str(not kit).lower()
  assert find('#sourceKit').get_attribute('aria-pressed')==str(kit).lower()
  assert titles() and all(('В комплекте' in text)==kit for text in titles())
  check()
 def rows(total):
  visible=find('#reading0 option').evaluate_all("(options) => options.map(o=>o.value)")
  other=[find('#reading'+str(n)).input_value() for n in (1,2)]
  picked=[key for key in other if key]
  assert len(picked)==len(titles())-1
  assert len(visible)+len(picked)==total==len(set(visible+picked))
  assert '— '+str(total)+'.' in find('#sourceInfo').inner_text()

 active(True);rows(3)
 assert titles()==['Telia_dk 68.0 · В комплекте']
 assert find('#reading1').input_value()==find('#reading2').input_value()==''
 assert 'Telia_dk 68.0 · из комплекта' in find('#howMany').inner_text()
 if w in (1280,390,320):page.screenshot(path=test/f'source-kit-{w}.png')
 find('#sourceApple').click();active(False);rows(681)
 find('#filterFile').fill('MTN_cy 72.0')
 assert 'Нет совпадений' in find('#pickStatus').inner_text() and not find('.hitline').count()
 for word in ('ьет_сн Кипр','MTN rbgh'):
  find('#filterFile').fill(word)
  assert find('.matchname strong').all_text_contents()==['MTN_cy 74.0']
 find('#filterFile').fill('MTN Кипр')
 assert find('.matchname strong').all_text_contents()==['MTN_cy 74.0']
 assert '1 из 681.' in find('#pickStatus').inner_text()
 if w in (1280,390,320):page.screenshot(path=test/f'source-apple-{w}.png')
 find('#sourceKit').click();active(True)
 assert find('#filterFile').input_value()=='MTN Кипр'
 assert find('.matchname strong').all_text_contents()==['MTN_cy 72.0 · В комплекте']
 assert '1 из 3.' in find('#pickStatus').inner_text()
 find('.clearquery').click()
 find('#reading1').select_option(index=1)
 find('#reading2').select_option(index=1)
 assert len(titles())==3 and len(set(titles()))==3
 active(True)
 # A build change resets the source even when both builds contain the same kit.
 pick('iPhone18,1','24B156');active(False);rows(679)
 assert len(titles())==1 and find('#sources').is_visible()
 find('#sourceKit').click();active(True);rows(2)
 pick('iPhone14,2','22H124');active(False);rows(683)
 find('#sourceKit').click();active(True);rows(1)
 assert titles()==['Telia_dk 62.0 · В комплекте'] and find('#reading1').is_disabled()
 for build in ('24D5036h','24D5036l'):
  pick('iPhone17,1',build);active(False);rows(680)
  assert find('#sources').is_hidden()
  find('#filterFile').fill('MTN_cy')
  assert find('.matchname strong').all_text_contents()==['MTN_cy 74.5.1']
  assert '1 из 680.' in find('#pickStatus').inner_text()
  find('.clearquery').click()
 # Exercise the actual selector in both language branches. The standalone
 # guide ships in Russian. Temporarily change lang only for this message.
 if w in (1280,320):
  def select_apple(slot,name):
   select=find('#reading'+str(slot))
   hit,=[n for n,s in enumerate(select.locator('option').all_text_contents()) if s.split(' · ')[0]==name]
   select.select_option(index=hit)
  initial_lang=page.locator('html').get_attribute('lang')
  try:
   for lang,version,removed,missing in (
     ('ru','Версии в новой сборке изменились','Из сравнения убраны','В этой сборке нет'),
     ('en-US','Versions changed in this build','Removed from the comparison','is unavailable in this build')):
    page.evaluate("lang=>{document.documentElement.lang=lang}",lang)
    pick('iPhone18,1','24C69')
    select_apple(0,'MTN_cy 74.0')
    select_apple(1,'ATT_TFW_US 74.0')
    select_apple(2,'MTS_ru 74.0')
    pick('iPhone18,1','24D5036h')
    active(False);rows(680)
    assert titles()==['MTN_cy 74.5.1','MTS_ru 74.5']
    note=find('#sourceInfo').inner_text()
    assert version in note and 'MTN_cy 74.0 → 74.5.1' in note
    assert removed in note and 'ATT_TFW_US 74.0' in note and 'MTS_ru 74.0 → 74.5' in note
    pick('iPhone18,1','24D5036l')
    assert titles()==['MTN_cy 74.5.1','MTS_ru 74.5'] and version not in find('#sourceInfo').inner_text()
    pick('iPhone18,1','24C69')
    select_apple(0,'ATT_TFW_US 74.0')
    pick('iPhone18,1','24D5036h')
    note=find('#sourceInfo').inner_text()
    assert missing in note and 'ATT_TFW_US 74.0' in note and titles()==['MTS_ru 74.5'] and titles()[0] in note
    select_apple(0,'MTN_cy 74.5.1')
    assert missing not in find('#sourceInfo').inner_text()
  finally:
   page.evaluate("lang=>{document.documentElement.lang=lang}",initial_lang)
  pick('iPhone17,1','24D5036l')
 if w==1280:
  # Trigger the actual change handlers for all 41 releases, including four tablet editions.
  output=page.evaluate("""() => {
    const select=document.getElementById('catalog'), result=[];
    for (const o of select.options){
      select.value=o.value;select.dispatchEvent(new Event('change'));
      const read=()=>Array.from(document.getElementById('reading0').options,x=>x.textContent.split(' · ')[0]);
      const apple=read(), kits=[], button=document.getElementById('sourceKit');
      if(button.getClientRects().length){button.click();kits.push(...read())}
      result.push([o.textContent,apple,kits]);
    }
    return result
  }""")
  assert len(output)==len(references)==41
  for title,apple,kit in output:
   reference,=[s for s in references if s['title']==title]
   for bundled,shown in ((False,apple),(True,kit)):
    expected=[r['name']+' '+r['version'] for r in reference['files'] if r['bundled']==bundled]
    assert shown==expected,(title,bundled,len(shown),len(expected))
  assert page.evaluate("""() => {
   const data={tablet:false,rows:[['Case','1','',1],['Case','1','',0]]};
   return [exactProfile(data,'Case@1'),exactProfile(data,'Case@1@kit'),exactProfile(data,'Case@2@kit'),
    exactProfile({...data,tablet:true},'Case@1@kit'),exactProfile({...data,rows:[...data.rows,data.rows[0]]},'Case@1@kit')]
  }""")==[1,0,-1,-1,-1]
 pick('iPhone18,1','24C69')
 # Both spellings refer to the exact requested version. A missing kit cannot open Apple.
 for key in ('Telia_dk@68.0','MTN_cy@72.0@kit'):
  page.goto(target.as_uri()+'#catalog=iPhone18,1/24C69&profile='+key)
  page.wait_for_function("key=>document.querySelector('#reading0 option:checked').textContent.startsWith(key)",
                         arg=key.removesuffix('@kit').replace('@',' ')+' · В комплекте')
  active(True)
 find('#sourceApple').click();active(False)
 prior=titles()
 page.goto(target.as_uri()+'#catalog=iPhone14,2/22H124&profile=Telia_dk@68.0')
 find('#missingProfile').wait_for(state='visible')
 assert 'В этом каталоге отсутствует Telia_dk 68.0' in find('#missingProfile').inner_text()
 assert 'iOS 18.7.2 (22H124)' in find('#missingProfile').inner_text() and prior==titles()
 pick('iPhone18,1','24B156')
 assert find('#missingProfile').is_hidden()
 find('#sourceKit').click()
 pick('iPad17,2','24C69');active(False);rows(315)
 assert find('#sources').is_hidden() and find('#allFacts tbody tr').count()==9
 assert 'комплект' not in find('#atlasView').inner_text().lower()
 pick('iPhone18,1','24C69');active(False);rows(681)
 print('PASS',w,'separate sources, two beta builds, explicit links, search, three kit slots and tablet',flush=True)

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
  assert page.locator('#build').input_value()=='9' and page.locator('#build option').count()==len(sample)
  assert '27.3.1 (24C101)' in page.locator('#build option:checked').inner_text()
  page.locator('#build').select_option('1')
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
  assert 'не поддерживает VoWiFi' in page.locator('.policy').inner_text()
  manual = page.locator('.manual')
  manual.locator('summary').click()
  assert manual.locator('dd').all_text_contents()[:3] == ['internet','internet','Оставьте оба поля пустыми']
  assert manual.locator('.manual-caution').count()==0 and 'internet.tele2.ru' in manual.inner_text()
  assert manual.locator('a').count()==2
  page.locator('#build').select_option('2')
  assert manual.locator('dd').first.is_visible() and '13 Pro' in manual.locator('.manual-caution').inner_text()
  assert 'Москва · iPhone 14 и новее' in manual.inner_text()
  page.locator('#build').select_option('1')
  manual.locator('summary').click()
  assert manual.locator('dd').first.is_hidden()
  assert page.locator('thead th').all_text_contents()[1:]==['Tele2_ru 74.0','MTN_cy 74.0']
  assert page.locator('tbody th').all_text_contents()==[
   'VoLTE по умолчанию','Переключатель VoLTE','EVS','5G Авто по умолчанию','Выбор 5G в меню',
   'Номер активации iMessage','APN интернета','Режим модема','APN для MMS','Адрес центра MMS','Сервер проверки услуг']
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
  assert 'Отдельно показаны общие правила' in page.locator('.comparison').inner_text()
  assert page.locator('tbody .kind').all_text_contents()[:6]==['Правило РФ']*3+['В ОС']*3
  assert 'Нет данных' not in page.locator('.comparison').inner_text()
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
  manual.locator('summary').click()
  assert '17 Pro' in manual.locator('.manual-caution').inner_text() and '14 Pro' in manual.inner_text()
  assert manual.locator('dt').all_text_contents()==['Режим модема · APN','Имя пользователя и пароль']
  manual.locator('summary').click()
  assert page.locator('thead th').all_text_contents()[1:]==['MegaFon_ru 74.0','MTN_cy 74.0']
  assert page.locator('tbody tr').count()==18
  assert 'Номер активации iMessage' in page.locator('tbody th').all_text_contents()
  page.locator(".net[data-id=mts] .selectnet").click()
  page.locator(".opt").nth(1).click()
  assert page.locator('thead th').all_text_contents()[1:]==['MTS_ru 74.0','Vodafone_ro 74.0']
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
  assert page.locator('.kit-action').count()==0
  assert page.locator('thead th').all_text_contents()[1:]==['MTS_ru 64.0','Vodafone_ro 64.0']
  assert '68.0' not in page.locator('.terms').inner_text()
  assert 'iOS 18.7.2 (22H124)' in page.locator('.comparison').inner_text()
  page.locator('#build').select_option('1')
  assert page.locator('.absent').count()==0
  assert all('комплект' not in t.lower() for t in page.locator('thead th,.extra option').all_text_contents())
  assert page.locator('.kit-action').inner_text()=='Открыть в комплекте · Telia_dk 68.0'
  assert 'Telia_dk%4068.0%40kit' in page.locator('.kit-action').get_attribute('href')
  page.locator('.kit-action').click()
  sources(page,w,check)
  page.locator('#ops').click()
  page.locator('#q').fill('Telia_dk 68.0')
  assert page.locator('.net[data-id=mts]').count()==0
  page.locator('#q').fill('')
  page.locator('#build').select_option('2')
  check()
  if w in (1280,320):
   for j in range(len(sample)):
    page.locator('#build').select_option(str(j))
    for op in page.locator('.selectnet').all():
     if op.get_attribute('aria-expanded')=='false':op.click()
     for c in page.locator('.opt').all():
      c.click();check()
      if page.locator('.extra').count():
       labels=page.locator('#items thead th').all_text_contents()[1:]
       assert not set(labels)&set(page.locator('.extra option').all_text_contents()[1:])
  check()
  page.locator('#build').select_option('1')
  page.locator('#atlas').click()
  assert page.locator('#catalog option').count()==41
  assert page.locator('#reading0 option').count()==681
  assert page.locator('#allFacts tbody tr').count()==31
  page.locator('#filterFile').fill('теле2 россия')
  page.get_by_role('button',name='Открыть отдельно Tele2_ru 74.0',exact=True).click()
  for name in ['MobiCom_mn','MTN_cy']:
   page.locator('#filterFile').fill(name)
   page.get_by_role('button',name='Добавить к сравнению '+name+' 74.0',exact=True).click()
  assert page.locator('#allFacts td').count()==93
  assert 'Нет данных' not in page.locator('#allFacts').inner_text()
  assert [page.locator('#reading'+str(i)+' option:checked').inner_text().split()[0] for i in range(3)]==['Tele2_ru','MobiCom_mn','MTN_cy']
  page.locator('#notes').check()
  assert page.locator('#allFacts details[open]').count()==93
  page.locator('#notes').uncheck()
  page.locator('#allFacts summary').first.click()
  page.locator('#filterFile').fill('xyz123-no-match')
  assert page.locator('#allFacts details[open]').count()==1
  assert 'Нет совпадений' in page.locator('#pickStatus').inner_text()
  page.locator('.clearquery').click()
  page.locator('#qField').fill('ChildSAs')
  assert page.locator('#allFacts tbody tr').count()==1
  assert page.locator('#allFacts details[open]').count()==3
  assert 'ChildSAs' in page.locator('#allFacts').inner_text()
  assert 'Показано 1 из 31. Совпадение в пояснениях. Учитываются' in page.locator('#howMany').inner_text()
  assert not page.locator('#notes').is_checked()
  page.locator('#qField').fill('SupportedDomains.WiFi')
  assert page.locator('#allFacts details[open]').count()==0
  assert page.locator('#allFacts tbody tr').count()==1
  assert 'Домен Wi-Fi не перечислен' in page.locator('#allFacts').inner_text()
  page.locator('#qField').fill('')
  page.locator('#delta').check()
  assert page.locator('#allFacts td.different').count()>0
  assert page.locator('#allFacts tbody tr').count()<31
  check()
  page.locator('#delta').uncheck()
  page.locator('#qField').fill('SupportedDomains.WiFi')
  page.locator('#catalog').select_option(label='iPhone 17 Pro · iOS 27.3.1 (24C101)')
  assert 'Пакеты сверены' in page.locator('#howMany').inner_text()
  assert page.locator('#qField').input_value()=='SupportedDomains.WiFi'
  page.locator('#catalog').select_option(label='iPad Air 4 · iPadOS 27.4 beta 1 (24D5036h)')
  assert page.locator('#qField').input_value()==''
  assert page.locator('#allFacts tbody tr').count()==9
  assert 'только функции мобильных данных' in page.locator('#howMany').inner_text()
  assert 'VoLTE' not in page.locator('#allFacts').inner_text()
  check()
  page.locator('#market').click()
  assert page.locator('#marketPad').get_attribute('aria-pressed')=='true'
  page.locator('#network').fill('МегаФон')
  assert 'MegaFon_ru' in page.locator('#networks').inner_text()
  assert page.locator('#networks a').get_attribute('href')=='https://support.apple.com/en-us/101586'
  page.locator('#marketPhone').click()
  assert 'Совпадений нет' in page.locator('#mCount').inner_text()
  page.locator('#network').fill('Беларусь')
  assert page.locator('#networks article').count()==3
  page.locator('#network').fill('MobiCom_mn')
  assert 'MobiCom · Монголия' in page.locator('#networks').inner_text()
  assert 'VoLTE' not in page.locator('#networks').inner_text()
  page.locator('#network').fill('')
  page.locator('#mNext').click()
  assert '13–24 из 571' in page.locator('#mCount').inner_text()
  check()
  page.locator('#ops').click()
  assert page.locator('#atlasView').is_hidden() and page.locator('#marketView').is_hidden()
  print('PASS',w,theme,'links, icons, widths, no network requests, 13 operators, target switch, totals')
  ctx.close()
 br.close()
