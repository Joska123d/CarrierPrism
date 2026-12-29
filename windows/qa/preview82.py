from pathlib import Path
import sys,os,base64,hashlib,re
from urllib.parse import unquote
sys.path.insert(0,str(Path(os.getenv('CP_QA_BROWSER','../qa-browser')).resolve()))
os.environ.setdefault('PLAYWRIGHT_BROWSERS_PATH',str(Path('../qa-chromium').resolve()))
from playwright.sync_api import sync_playwright
out=Path(sys.argv[1]).resolve()
post=(out/'4PDA-post.txt').read_text('utf-8-sig')
test=Path('tmp')/sys.argv[2];test.mkdir(exist_ok=True,parents=True)
pagepath=out/'Предпросмотр.html'
with sync_playwright() as pw:
 br=pw.chromium.launch(headless=True)
 for w,h,theme in [(1280,920,'light'),(390,844,'dark'),(320,740,'light'),(1024,710,'dark'),(768,955,'light')]:
  ctx=br.new_context(viewport={'width':w,'height':h},color_scheme=theme,offline=True)
  page=ctx.new_page()
  errors=[]; extern=[]
  page.on('pageerror',lambda e: errors.append(str(e)))
  page.on('console',lambda msg:errors.append(str(msg.text)[:250]) if msg.type=='error' else None)
  page.on('request',lambda r:extern.append(r.url[:100]) if r.url.startswith(('http://','https://')) else None)
  page.add_init_script("Object.defineProperty(navigator,'clipboard',{value:{writeText: async t=>{window.copied=t}},configurable:true})")
  page.goto(pagepath.as_uri(),wait_until='load')
  assert page.locator('#text').input_value()==post, 'Raw source differs from post'
  assert page.locator('details').count()==6
  # Match every public link and its order, including per-release changes.
  expected_links=re.findall(r'\[url=(https://[^\]]+)\]',post)
  assert expected_links and page.locator('#preview a').evaluate_all("links=>links.map(a=>a.getAttribute('href'))")==expected_links
  def fits():
   assert page.evaluate('document.documentElement.scrollWidth <= window.innerWidth'), ('overflow',w)
  fits()
  if w in (1280,390,320):page.screenshot(path=test/f'preview-{w}.png',full_page=False)
  assert page.locator('#jump option').count()==7
  headings=re.findall(r'^\[spoiler=([^\]]+)\]',post,re.M)
  assert len(headings)==len(set(headings))==6
  for i,name in enumerate(headings):
   page.locator('#jump').select_option(str(i))
   det=page.locator('details').nth(i)
   assert det.evaluate("d=>d.open")
   assert det.locator('summary').inner_text()==name
   assert det.locator('summary').bounding_box()['y']>page.locator('.top').bounding_box()['height']-1
   if name.startswith('Какие iPhone') and w==1280:page.screenshot(path=test/'jump-compatibility.png')
   det.locator('summary').click()
   assert not det.evaluate("d=>d.open")
  page.evaluate("window.scrollTo(0,0)")
  page.locator('#copy').click()
  assert page.evaluate('window.copied')==post,(w,'copy')
  page.locator('#tab-source').click()
  assert page.locator('#text').is_visible() and not page.locator('#jump').is_visible()
  fits()
  page.locator('#tab-preview').click()
  page.locator('#expand').click()
  assert page.locator('details[open]').count()==6
  fits()
  page.locator('#expand').click()
  assert page.locator('details[open]').count()==0
  for e in page.locator('summary').all():
   e.click()
  assert page.locator('details[open]').count()==6
  fits()
  assert page.locator('pre').inner_text().strip() in post
  assert page.locator('.pic img').count()==4
  for e in page.locator('.pic').all():
   name=e.get_attribute('data-file')
   assert base64.b64decode(e.locator('img').get_attribute('src').split(',')[1])==(out/'Вложения'/name).read_bytes()
   e.click()
   assert page.locator('#viewer').is_visible()
   page.wait_for_function('document.querySelector("#full").naturalWidth>0')
   assert page.locator('#viewer').evaluate("""d=>{
     const rect=d.getBoundingClientRect();
     const figure=d.querySelector('figure');
     const box=figure.getBoundingClientRect();
     const img=d.querySelector('img').getBoundingClientRect();
     return rect.left>=0 && rect.right<=document.documentElement.clientWidth+1 &&
       rect.bottom<=window.innerHeight+1 && d.scrollWidth<=d.clientWidth+1 &&
       figure.scrollWidth<=figure.clientWidth+1 && img.left>=box.left-1 &&
       img.right<=box.right+1 && img.width>0 && img.height>0;
   }"""),(w,name)
   fits()
   page.keyboard.press('Escape')
   assert not page.locator('#viewer').is_visible()
  for e in page.locator('a[href]').all():
   url=e.get_attribute('href')
   if not url.startswith(('https://','data:')): assert (out/unquote(url)).exists(),url
  assert not errors, errors[:2]
  assert not extern,extern
  print('PASS',w,theme,'copy, previews, SHA text, spoiler, links, screenshots, no overflow or external requests')
  ctx.close()
 br.close()
