from pathlib import Path
import sys,os,base64,json
sys.path.insert(0,str(Path(os.getenv('CP_QA_BROWSER','../qa-browser')).resolve()))
os.environ.setdefault('PLAYWRIGHT_BROWSERS_PATH',str(Path('../qa-chromium').resolve()))
from playwright.sync_api import sync_playwright
target=Path(sys.argv[1]).resolve();test=Path('tmp')/sys.argv[2];test.mkdir(exist_ok=True,parents=True)
sample=json.loads(Path('app/Assets/GuideExamples.json').read_bytes())['snapshots']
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
  assert page.locator('#build').input_value()=='1' and page.locator('#build option').count()==9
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
  page.locator('.detail input').uncheck()
  assert page.locator('tbody tr').count()==31
  page.locator('.detail input').check()
  page.locator('.net[data-id=mega] .selectnet').click()
  assert page.locator('tbody tr').count()==17
  page.locator(".net[data-id=mts] .selectnet").click()
  page.locator(".opt").nth(1).click()
  assert page.locator('tbody tr').count()==17
  page.locator('#build').select_option('2')
  assert page.locator('table').count()==0 and '68.0' in page.locator('.detail:visible').inner_text()
  check()
  if w in (1280,320):
   for j in range(9):
    page.locator('#build').select_option(str(j))
    for op in page.locator('.selectnet').all():
     if op.get_attribute('aria-expanded')=='false':op.click()
     for c in page.locator('.opt').all():
      c.click();check()
  check()
  print('PASS',w,theme,'links, icons, widths, no network requests, 13 operators, target switch, totals')
  ctx.close()
 br.close()
