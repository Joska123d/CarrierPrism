from pathlib import Path
from base64 import b64encode
from hashlib import sha256
from html import escape
from urllib.parse import quote
import re,json,sys
out=Path(sys.argv[1]).resolve()
book=json.loads(Path('app/Assets/ProfileGuide.json').read_bytes())
permitted={escape(entry['url']) for entry in book['sources'].values()}
permitted.update("https://4pda.to/forum/index.php?showtopic=1055886&amp;view=findpost&amp;p="+p for p in ('146503987','146502270','146504131','146504089'))
project='https://github.com/Joska123d/CarrierSelector'
permitted.add('https://github.com/carrierselector/CarrierSelector/releases/tag/v7.0.1')
permitted.update(project+tail for tail in ('','/tree/v8.4.1/windows','/releases/tag/v8.4.1',
    '/releases/download/v8.4.1/CarrierSelector-8.4.1-Portable-Windows-x64.zip',
    '/releases/download/v8.4.1/CarrierSelector-8.4.1-Guide.html'))
post=(out/'4PDA-post.txt').read_text('utf-8-sig')
zipname='CarrierSelector-8.4.1-Portable-Windows-x64.zip'
folder='Вложения'
attach=out/folder
size=(attach/zipname).stat().st_size/1048576
def b64(s):
    return b64encode(s).decode('ascii')
def line(s):
    s=escape(s)
    def link(m):
        url=m[1]
        assert url in permitted,url
        return f'<a href="{url}" target="_blank" rel="noopener noreferrer">{m[2]}</a>'
    s=re.sub(r'\[url=(https://[^\]\s]+)\]([^\[]+)\[/url\]',link,s)
    s=s.replace('[b]','<strong>').replace('[/b]','</strong>').replace('[size=3]','<span class="title">').replace('[/size]','</span>')
    assert '[' not in s and ']' not in s,s
    return s
def render(body):
    parts=[]
    def prose(text):
        for para in text.strip().split('\n\n'):
            if not para.strip(): continue
            lines=para.strip().splitlines()
            waslist=False
            for i,r in enumerate(lines):
                if r.startswith('• '):
                    if not waslist: parts.append('<ul>')
                    parts.append('<li>'+line(r[2:])+'</li>')
                    waslist=True
                else:
                    if waslist: parts.append('</ul>')
                    waslist=False
                    p=line(r)
                    if r.startswith('[size='): parts.append('<h1>'+p+'</h1>')
                    elif r.startswith('[b]') and r.endswith('[/b]') and r.count('[b]')==1:
                        parts.append('<h2>'+p+'</h2>')
                    elif r==zipname: parts.append('<p class="file">'+p+'</p>')
                    elif i>0: parts.append('<p class="compact">'+p+'</p>')
                    else: parts.append('<p>'+p+'</p>')
            if waslist: parts.append('</ul>')
    pos=0
    for m in re.finditer(r'\[spoiler=([^\]]+)\]\n(.*?)\n\[/spoiler\]',body,re.S):
        prose(body[pos:m.start()])
        parts.append('<details><summary>'+escape(m[1])+'</summary><div class="fold">')
        inner=m[2]
        if inner.startswith('[code]') and inner.endswith('[/code]'):
            parts.append('<pre>'+escape(inner[6:-7])+'</pre>')
        else: prose(inner)
        parts.append('</div></details>')
        pos=m.end()
    prose(body[pos:])
    return '\n'.join(parts)
gallery=[]
specs=[('01-Guide.png','Гид по профилям','t2 · выбор профиля и проверка звонков по Wi-Fi'),
       ('02-Compare.png','Сравнение','MegaFon_ru и MTN_cy · отличия по группам'),
       ('03-Filters.png','Подбор','Как найти пакеты с приоритетом Wi-Fi, EVS и правкой APN'),
       ('04-Belarus.png','МТС Беларусь','Сравнение с Telia_dk для МТС Беларуси'),
       ('05-iOS.png','Выпуски ОС','Какие пакеты обновились до 74.0'),
       ('06-Download.png','Загрузки','Загружен MobiCom_mn версии 74.0 из каталога iOS 27.3'),
       ('07-iPad.png','iPad Cellular','Каталог iPadOS 27.3 для iPad Pro 11″ (M5)')]
networks=book['entries'][:-1]
jump='<option value="">Перейти к оператору…</option>'
for region in ('Россия','Беларусь'):
    jump+='<optgroup label="'+region+'">'
    for n,item in enumerate(networks):
        if item['country']==region:
            jump+=f'<option value="{n}">{escape(item["name"])} · {region}</option>'
    jump+='</optgroup>'
for i,(file,cap,alt) in enumerate(specs,1):
    image=(attach/file).read_bytes()
    gallery.append(f'<button type="button" class="pic" data-caption="{escape(alt)}" data-file="{file}" aria-label="Увеличить — {escape(alt)}"><img alt="{escape(alt)}" src="data:image/png;base64,{b64(image)}"><span>{i:02} · {escape(cap)}</span></button>')
css=r"""
:root{color-scheme:light;--bg:#eff3f9;--card:#fff;--line:#dce4ef;--ink:#17243a;--muted:#536581;--accent:#1555c2;--button:#1b58ce;--soft:#f4f7fc;--sel:#e7effe;--shadow:0 6px 24px #172f5f08}
*{box-sizing:border-box}
body{margin:0;background:var(--bg);color:var(--ink);font:16px/1.53 "Segoe UI Variable","Segoe UI",Arial,sans-serif}
button,textarea{font:inherit;color:inherit}button{border:0;cursor:pointer;background:none;padding:0}
a{color:var(--accent);text-decoration:underline;text-underline-offset:3px;text-decoration-thickness:1px}
a:hover{text-decoration-thickness:2px}
:focus-visible{outline:3px solid #618feb;outline-offset:3px}
.top{border-bottom:1px solid var(--line);background:var(--card);position:sticky;top:0;z-index:5}
.wrap{width:min(1216px,94%);margin:auto}
header{display:flex;align-items:center;justify-content:space-between;gap:12px;padding:15px 0}
.brand{display:flex;gap:12px;align-items:center;font-size:19px;font-weight:650;letter-spacing:-.4px}
.brand small{display:block;color:var(--muted);font-size:13px;font-weight:400;letter-spacing:0}
.mark{display:grid;place-items:center;line-height:1;width:42px;height:42px;border-radius:12px;background:linear-gradient(145deg,#175bca,#2334a7);color:white;flex:none}
.action{display:inline-flex;align-items:center;justify-content:center;gap:9px;min-height:42px;padding:9px 16px;border-radius:9px;font-size:15px;font-weight:600;background:var(--button);color:white;white-space:nowrap;box-shadow:0 2px 3px #03348713}
.action:hover{filter:brightness(.93)}.action:active{filter:brightness(.85)}
#status{position:fixed;bottom:18px;left:50%;transform:translateX(-50%);background:#173256;color:#fff;max-width:92vw;width:max-content;padding:12px 18px;font-size:15px;border-radius:12px;box-shadow:0 8px 24px #121e4440;z-index:8}
#status:empty{display:none}
main{display:grid;grid-template-columns:minmax(0,1fr) 336px;gap:22px;align-items:start;padding:25px 0 42px}
.card{background:var(--card);border:1px solid var(--line);border-radius:16px;box-shadow:var(--shadow);min-width:0}
nav{display:flex;align-items:center;border-bottom:1px solid var(--line);padding:11px 22px;gap:6px;flex-wrap:wrap}
nav button,nav a{font-size:14px;font-weight:600;padding:7px 12px;border-radius:8px;color:var(--muted);text-decoration:none}
nav button[aria-pressed=true]{color:var(--accent);background:var(--sel)}
nav a{font-weight:500;margin-left:auto;color:var(--accent)}
nav button:hover,nav a:hover,.close:hover{background:var(--soft)}
article{padding:27px 32px 32px;overflow-wrap:anywhere;line-height:1.55}
h1,h2,h3,p,pre,ul{margin:0}
h1{font-size:1.41rem;letter-spacing:-.48px;line-height:1.26;margin-bottom:8px}
h1+p{font-size:15px;color:var(--muted);margin:0 0 3px}h1+p+p{margin:0 0 17px;font-size:15px} h2 strong{font-weight:660} .file{font:14px/1.45 Consolas,monospace;margin:3px 0;color:var(--ink)}.compact{margin-top:3px} .fold p{margin:12px 0 0}.fold ul+p{margin-top:12px}
h2{font-size:1.12rem;line-height:1.34;margin:22px 0 8px}
p{margin-top:12px}h2+p,.fold p:first-child{margin-top:5px}
strong,h2{font-weight:650}ul{margin:10px 0;padding-left:1.3em}li{padding-left:2px;margin:6px 0}li::marker{color:var(--accent)}
details{margin-top:14px;border:1px solid var(--line);border-radius:10px;overflow:hidden}
details+details{margin-top:7px}
summary{font-size:15px;font-weight:600;line-height:1.4;padding:12px 14px;cursor:pointer;background:var(--soft);color:var(--accent);list-style:none;display:flex;align-items:baseline;gap:10px}
summary::-webkit-details-marker{display:none}
summary:before{display:block;flex:none;content:"";width:7px;height:7px;border-right:2px solid currentColor;border-bottom:2px solid currentColor;transform:rotate(-45deg) translateY(-1px)}
details[open] summary:before{transform:rotate(45deg) translateY(-2px)}
summary:hover,summary:focus-visible{background:var(--sel)}
summary:focus-visible{outline-offset:-3px}
.fold{padding:13px 17px 18px;font-size:15px}
pre{white-space:pre-wrap;overflow-wrap:anywhere;font:13px/1.6 Consolas,monospace;user-select:all}
#source{padding:20px}
textarea{width:100%;height:68vh;resize:vertical;font:15px/1.58 Consolas,monospace;border:1px solid var(--line);border-radius:10px;background:var(--soft);padding:18px;display:block}
aside{padding:22px;position:sticky;top:89px;font-size:14px;line-height:1.45;max-height:calc(100vh - 106px);overflow:auto;scrollbar-width:thin}
#jump{max-width:100%;width:202px;font-size:14px;background:var(--soft);border:1px solid var(--line);border-radius:8px;color:var(--ink);padding:7px;cursor:pointer}
details{scroll-margin-top:92px}
@media (max-width:850px){aside{overflow:visible;max-height:none}#jump{width:100%;order:5}}
@media (max-width:480px){.brand small{max-width:118px}}
aside h2{margin:0 0 6px;font-size:19px;letter-spacing:-.18px}
aside p{color:var(--muted);margin:8px 0 14px}
.package{display:flex;align-items:center;color:var(--ink);text-decoration:none;gap:11px;padding:13px;border:1px solid var(--line);border-radius:11px;font-size:15px}
.package svg{color:var(--accent);flex:none}.package small{display:block;color:var(--muted);font-size:13px;margin-top:3px}
.package:hover,.pic:hover img{border-color:var(--accent)}
.grid{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:13px 10px;margin:19px 0 14px}
.pic{text-align:left;overflow-wrap:anywhere;align-self:start;min-width:0}
.pic img{border-radius:8px;display:block;border:1px solid var(--line);aspect-ratio:1.6;width:100%;object-fit:contain;background:var(--soft)}
.pic span{display:block;margin-top:5px;font-weight:500;font-size:12px}
.folder{display:inline-block;font-size:14px;font-weight:600;padding:5px 0}
.foot{border-top:1px solid var(--line);padding-top:14px;margin:12px 0 0;font-size:13px}
dialog{background:var(--card);color:var(--ink);max-width:96vw;max-height:96vh;padding:14px;border:1px solid var(--line);border-radius:15px;box-shadow:0 14px 80px #102e6930}
dialog::backdrop{background:#0b1528b8}
dialog figure{margin:0}
#full{max-width:90vw;max-height:78vh;height:auto;width:auto;display:block;margin:auto;border-radius:6px}
figcaption{display:flex;gap:14px;justify-content:space-between;align-items:center;padding:0 4px 12px;font-size:15px}
.close{line-height:1;padding:4px 8px;border-radius:6px;font-size:23px}
@media (max-width:1040px){main{grid-template-columns:minmax(0,1fr) 288px;gap:14px}article{padding:22px}aside{padding:17px}}
@media (max-width:850px){.wrap{width:min(96%,720px)}main{grid-template-columns:minmax(0,1fr);padding-top:12px}aside{position:static}.grid{grid-template-columns:repeat(4,minmax(0,1fr))}}
@media (max-width:560px){body{font-size:15px}.mark{display:none}.brand{font-size:15px;line-height:1.23}.brand small{font-size:12px;margin-top:3px}.action{font-size:13px;gap:6px;padding:8px 10px;min-height:40px}.action svg{width:16px}article{padding:18px 15px 22px}nav{gap:2px;padding:9px}nav button,nav a{font-size:13px;padding:7px 6px}h1{font-size:19px}h1+p{font-size:14px}h2{font-size:17px}summary{font-size:14px}.grid{grid-template-columns:repeat(2,minmax(0,1fr))}header{padding:12px 2px}#source{padding:10px}textarea{font-size:13px;padding:10px}.pic span{font-size:13px}}
@media (max-width:365px){.action svg{display:none}.action{font-size:12px}.brand{font-size:14px}header{gap:5px}nav button,nav a{font-size:11.5px;padding:7px 4px}}
@media (prefers-color-scheme:dark){:root{color-scheme:dark;--bg:#101722;--card:#182233;--ink:#e7edf9;--muted:#b3c2db;--line:#374760;--accent:#98baff;--button:#265cdc;--soft:#212f45;--sel:#2a3c5a}#status{background:#e5edfc;color:#10243e}}
"""
js=r"""'use strict';
const one=id=>document.getElementById(id);
let timer=0;
function notice(message){
 clearTimeout(timer);
 one("status").textContent=message;
 timer=setTimeout(()=>{one("status").textContent=""},4000);
}
function displayRaw(raw){
 one('preview').hidden=raw;
 one('source').hidden=!raw;
 one('expand').hidden=raw;
 one('jump').hidden=raw;
 one('tab-preview').setAttribute('aria-pressed',String(!raw));
 one('tab-source').setAttribute('aria-pressed',String(raw));
}
one('jump').onchange=()=>{
 const boxes=document.querySelectorAll('#preview details');
 const id=one('jump').value;
 if(id==='')return;
 const box=boxes[Number(id)];
 if(!box)return;
 box.open=true;
 box.querySelector('summary').focus({preventScroll:true});
 box.scrollIntoView({block:'start'});
 one('jump').selectedIndex=0;
};
one('expand').onclick=()=>{
 const items=[...document.querySelectorAll('#preview details')];
 const open=items.some(d=>!d.open);
 items.forEach(el=>{el.open=open;});
};
document.querySelectorAll('#preview details').forEach(el=>el.addEventListener('toggle',()=>{
 one('expand').textContent=document.querySelector('#preview details:not([open])')?'Раскрыть всё':'Свернуть всё';
}));
one('tab-preview').onclick=()=>displayRaw(false);
one('tab-source').onclick=()=>displayRaw(true);
one('copy').onclick=async()=>{
 const area=one('text');
 const success='Скопировано. Прикрепите ZIP и скриншоты отдельно.';
 try{
  await navigator.clipboard.writeText(area.value);
  notice(success);
 }catch(e){
  const wasHidden=one('source').hidden;
  const y=window.scrollY;
  displayRaw(true);
  area.focus({preventScroll:true});
  area.select();
  let ok=false;
  try{ok=document.execCommand('copy')}catch(e){}
  if(ok){
   displayRaw(!wasHidden);
   one('copy').focus({preventScroll:true});
   window.scrollTo(0,y);
   notice(success);
  }else{
   area.scrollIntoView({block:'center'});
   notice('Текст выделен. Нажмите Ctrl+C для копирования.');
  }
 }
};
const viewer=one('viewer');
document.querySelectorAll('.pic').forEach(button=>{
 button.onclick=()=>{
  const img=button.querySelector('img');
  one('full').src=img.src;
  one('full').alt=img.alt;
  one('caption').textContent=button.dataset.caption;
  one('original').href=img.src;
  one('original').download=button.dataset.file;
  viewer.showModal();
 };
});
one('dismiss').onclick=()=>viewer.close();
viewer.onclick=ev=>{if(ev.target===viewer)viewer.close()};
"""
def hashed(text): return "'sha256-"+b64(sha256(text.encode()).digest())+"'"
csp="default-src 'none'; script-src "+hashed(js)+"; style-src "+hashed(css)+"; img-src data:; connect-src 'none'; base-uri 'none'; form-action 'none'"
def icon(inside,w=20):
    return f'<svg aria-hidden="true" focusable="false" width="{w}" height="{w}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">{inside}</svg>'
brand=icon('<path d="M5 18v-4m7 4V9m7 9V5" stroke-width="4"/>',25)
clip=icon('<rect x="8" y="7" width="12" height="14" rx="2"/><path d="M15 4V3H5a2 2 0 0 0-2 2v10h2"/>')
archive=icon('<path d="M3 4h18v5H3zM5 9v11h14V9M10 13h4"/>',26)
page=f"""<!doctype html>
<html lang="ru"><head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="{csp}">
<meta name="referrer" content="no-referrer">
<title>CarrierSelector 8.4.1 — пост для 4ПДА</title>
<style>{css}</style></head>
<body>
<div class="top"><header class="wrap"><div class="brand"><div class="mark">{brand}</div><div>Пост для 4ПДА<small>CarrierSelector 8.4.1 · 15.12.2026</small></div></div>
<button type="button" class="action" id="copy">{clip}Скопировать BBCode</button></header></div>
<main class="wrap">
<section class="card" aria-label="Сообщение для форума">
<nav aria-label="Режим просмотра"><button id="tab-preview" aria-pressed="true" aria-controls="preview">Предпросмотр</button><button id="tab-source" aria-pressed="false" aria-controls="source">BBCode</button>
<button type="button" id="expand">Раскрыть всё</button><select id="jump" aria-label="Перейти к оператору">{jump}</select><a href="4PDA-post.txt" download>TXT ↓</a></nav>
<article id="preview">{render(post)}</article>
<div id="source" hidden><textarea readonly id="text" aria-label="Полный BBCode" spellcheck="false">{escape(post,quote=False)}</textarea></div>
</section>
<aside class="card">
<h2>Вложения к посту</h2>
<p>Вставьте BBCode в редактор 4ПДА и прикрепите ZIP и семь снимков из папки «Вложения».</p>
<a class="package" href="{quote(folder)}/{zipname}" download aria-label="Открыть архив {zipname}">{archive}<span><strong>CarrierSelector 8.4.1</strong><small>Windows 10 и 11 x64 · ZIP · {str(round(size,1)).replace('.',',')} МБ</small></span></a>
<div class="grid">{''.join(gallery)}</div>
<a class="folder" href="{quote(folder)}/">Открыть папку вложений ↗</a>
<p class="foot">Перед отправкой проверьте в редакторе 4ПДА, что снимки собраны под спойлером. <a href="https://4pda.to/forum/index.php?showtopic=1073338" rel="noopener noreferrer" target="_blank">Справка 4ПДА</a></p>
<p class="foot">Это локальный предпросмотр. На форуме оформление может отличаться. В буфер копируется только текст сообщения с разметкой.</p>
</aside>
</main>
<div id="status" role="status" aria-live="polite"></div>
<dialog id="viewer" aria-labelledby="caption"><figure><figcaption><strong id="caption"></strong><a id="original" download>PNG</a><button type="button" id="dismiss" class="close" aria-label="Закрыть">×</button></figcaption><img id="full" alt=""></figure></dialog>
<script>{js}</script>
</body></html>"""
target=out/'Предпросмотр.html'
target.write_bytes(page.encode('utf8'))
print(target, target.stat().st_size)
