from pathlib import Path
import re,sys,hashlib,base64,json
root=Path(__file__).resolve().parents[1]
def asset(name):return json.loads((root/'app/Assets'/name).read_bytes())
def b64(b):return base64.b64encode(b).decode('ascii')
def integrity(t):return "'sha256-"+b64(hashlib.sha256(t.encode()).digest())+"'"
book=asset('ProfileGuide.json')
brief=json.loads((root/'dev/Table82.json').read_bytes())
data=asset('GuideExamples.json')
data['snapshots'].extend(json.loads(f.read_bytes()) for f in sorted((root/'app/Assets/Guides').glob('iPhone*.json')))
data['snapshots']=[s for s in data['snapshots'] if s['target']['product'].startswith('iPhone')]
(root/'artifacts').mkdir(exist_ok=True)
names=set()
ops=book['entries'][:-1]
images={}
for net in ops:
 id=net['id']
 assert id in brief and brief[id][0]==net['choices'][0]['key']
 if net['native']:names.add(net['native'])
 for p in net['choices']:
  if p['key']:names.add(p['key'].split('@')[0])
 logo=next((root/'app/Assets/Operators').glob(id+'.*'))
 images[id]='data:image/'+('jpeg' if logo.suffix=='.jpg' else 'png')+';base64,'+b64(logo.read_bytes())
for s in data['snapshots']:
 s['files']=[f for f in s['files'] if f['name'] in names]
sourced={key:book['sources'][key] for key in set(ref for op in ops for ref in op['refs'])}
d=dict(ops=ops,brief=brief,logos=images,sources=sourced,s=data['snapshots'],fields=data['fields'],order=[0,1,6,18,19,2,3,4,5,16,17,7,8,9,10,20,21,22,11,12,23,24,13,27,14,15,25,26,28,29,30])
assert len(d['ops'])==13 and len(d['fields'])==31 and sorted(d['order'])==list(range(len(d['fields'])))
payload=json.dumps(d,ensure_ascii=False,separators=(',',':'),sort_keys=True).replace('<',r'\u003c')
js=(root/'dev/Table82.js').read_text('utf8');style=(root/'dev/Table82.css').read_text('utf8')
policy="default-src 'none'; script-src "+integrity(js)+"; style-src "+integrity(style)+"; img-src data:; connect-src 'none'; base-uri 'none'; form-action 'none'"
doc=f"""<!doctype html>
<html lang="ru"><head>
<meta charset="UTF-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="{policy}">
<meta name="referrer" content="no-referrer">
<title>Сравнение профилей для iPhone • Россия и Беларусь • CarrierPrism 8.10.0</title>
<style>{style}</style></head>
<body><header><div class="wrap"><div class="brand">CarrierPrism <b>8.10.0</b></div><div class="day">24 декабря 2026 г.</div></div></header>
<main class="wrap">
<h1>Профили для SIM России и Беларуси</h1>
<p class="lead">Выберите модель, сборку iOS и оператора. В таблице {len(d["s"])} каталогов для iPhone. Сравните до трёх профилей, откройте отзывы и посмотрите, какие настройки стоит проверить на своей SIM.</p>
<div class="bar"><div class="flagset" role="group" aria-label="Страна"><button aria-pressed="true">Все</button><button aria-pressed="false">Россия</button><button aria-pressed="false">Беларусь</button></div>
<input type="search" id="q" placeholder="Оператор, профиль, домен или APN" aria-label="Поиск по оператору, профилю, домену сервера или APN">
<select id="build" aria-label="Модель iPhone и сборка iOS"></select></div>
<noscript><p>Чтобы сравнить профили, откройте файл в браузере с включённым JavaScript. Интернет для сравнения не требуется.</p></noscript>
<section class="panel" aria-label="Операторы">
<div class="grid head"><span>Оператор · <span id="count" aria-live="polite"></span></span><span>Штатный и APN</span><span>С чего начать</span><span>Зачем</span><span>Что учесть</span><span></span></div>
<div id="items"></div>
<div id="nothing" hidden>Совпадений нет. <button id="reset">Сбросить поиск</button></div>
</section>
<div class="foot">
<p><b>Как читать таблицу.</b> В таблице 31 параметр. Цвет выделяет отличия от штатного профиля. Чтобы добавить третий столбец, откройте оператора с двумя доступными вариантами. Число отличий не показывает качество связи. «Нет данных» означает, что приложение не нашло явное значение. Встроенный пример не подтверждает совместимость с вашим iPhone.</p>
<p>Для четырёх сетей отдельного профиля по названию в этих каталогах нет. Посмотрите, какой пакет использует ваша SIM. Если связь устраивает, можно оставить текущий. Перед сменой сохраните параметры интернета и раздачи.</p>
<p>Подборка по <a href="{book['sources']['f6415']['url'].replace('&','&amp;')}" target="_blank" rel="noopener noreferrer">обзору yvl86 и обсуждению на 4PDA</a>. Данные профилей проверены в CarrierPrism 8.10.0. Отзывы собраны к 24 декабря 2026 года. Ссылки на отдельные проверки находятся в карточках. Для расчётов сеть не используется.</p>
</div></main>
<script type="application/json" id="records">{payload}</script><script>{js}</script></body></html>"""
out=Path(sys.argv[1]);out.write_bytes(doc.encode('utf8'))
print(out.name,out.stat().st_size)
