"use strict";
const $=id=>document.getElementById(id);
const db=JSON.parse($("records").textContent);
// Restore only whole paragraphs and ordered vectors from the verified export.
// No code or markup comes from the embedded data.
if(db.schema!==2)throw new Error("Неизвестный формат справочника");
for(const r of db.pool)r[4]=r[4].map(n=>db.paragraphs[n]).join("\n");
for(const c of db.catalogs){c.topics=c.ids.map(n=>db.shortcuts[n]);c.ids=c.ids.map(n=>db.vectors[n])}
delete db.shortcuts;
const relatedSettings=new WeakMap();
for(const [id,value] of Object.entries(db.related))relatedSettings.set(db.pool[Number(id)],value);
delete db.related;
delete db.paragraphs;delete db.vectors;
const comparison=$("items");
let mode="Все",selected="",choice={},only=true,section="Все";
const extras=Object.create(null);
const expanded=new Set();
function tag(name,cl,text){const el=document.createElement(name);if(cl)el.className=cl;if(text!==undefined)el.textContent=text;return el}
function textcell(c,t){return tag("span",c,t)}
function button(c,t,call){const el=tag("button",c,t);el.type="button";el.onclick=call;return el}
function press(b,on){b.setAttribute("aria-pressed",String(on))}
function query(t){return (t||"").toLocaleLowerCase("ru").normalize("NFD").replace(/\p{M}/gu,"").replace(/[^\p{L}\p{N}]/gu,"")}
// Use the two desktop keyboard layouts only for words. Short country codes,
// versions and tokens already mixing scripts must remain literal.
function profileTerms(text){
 const english="\u0060qwertyuiop[]asdfghjkl;'zxcvbnm,.",russian="ёйцукенгшщзхъфывапролджэячсмитьбю";
 return text.trim().split(/\s+/).filter(Boolean).map(token=>{
  const literal=query(token),lower=token.toLowerCase(),latin=/[a-z]/.test(lower);
  if(token.length>96||literal.length<3||latin===/[а-яё]/.test(lower)||(lower.match(/\p{L}/gu)||[]).length<3)return [literal];
  const from=latin?english:russian,to=latin?russian:english;
  const alt=query(Array.from(lower,c=>to[from.indexOf(c)]??c).join(""));
  return alt.length>=3&&alt!==literal?[literal,alt]:[literal]
 }).filter(pair=>pair[0])
}
function profileHit(value,terms){return terms.every(pair=>pair.some(word=>value.includes(word)))}
const service=db.fields.indexOf("Сервер проверки услуг");
function hosts(n){
 return [n.native,...n.choices.map(c=>c.key)].map(k=>file(k)?.values?.[service]).filter(v=>v?.includes("."))
}
function found(n,terms){const data=[n.name,n.country,n.aliases,n.apn,n.native,n.goal,...hosts(n),n.manualApn?.cellular,n.manualApn?.modem,...(n.manualApn?.other||[]).map(x=>x.value),...operatorChoices(n).map(c=>c.key+" "+c.title),...db.brief[n.id]].map(query).join(" ");
 return (mode==="Все"||mode===n.country)&&profileHit(data,terms)}
function ref(key){let src=db.sources[key],x=tag("a",null,src.label);x.href=src.url;x.target="_blank";x.rel="noopener noreferrer";return x}
function referencedFile(key){
 const sample=db.s[$("build").selectedIndex],index=sample.byKey[key];
 return Number.isInteger(index)?sample.files[index]:null
}
function file(key){
 const result=referencedFile(key);
 return result&&!result.bundled?result:null
}
function operatorChoices(op){
 return op.choices.filter(c=>!c.key.includes("@")||file(c.key))
}
function caption(f){return f.name+" "+f.version+(f.bundled?" · В комплекте":"")}
// Do not read edited markup as evidence. All indices were produced by the
// desktop export and rechecked against the build, name, version and order.
const refsByFile=new WeakMap();
for(const sample of db.s){
 const part=db.catalogs[sample.atlas];
 sample.files.forEach((f,i)=>refsByFile.set(f,part.ids[sample.reads[i]]));
}
function observed(f,i){return db.pool[refsByFile.get(f)[i]]}
function direct(r){return r[2]==="File"||r[2]==="Board"}
function contextual(r){return ["Conditional","Companion","Region","System"].includes(r[2])}
function signature(entry){return contextual(entry)?entry[1]+" · "+entry[0]:entry[0]}
function distinct(a,b,i){
 if(a.values[i]!==b.values[i])return true;
 const f=observed(a,i),s=observed(b,i);
 if(i===26&&direct(f)&&direct(s)&&f[5]&&s[5])return f[5]!==s[5];
 return (contextual(f)||contextual(s))&&signature(f)!==signature(s)
}
function count(a,b){return a&&b?a.values.reduce((n,x,i)=>n+(distinct(a,b,i)?1:0),0):null}
function fieldRef(catalog,row,i){
 const platform=catalog.tablet?"iPad":"iPhone",key=catalog.rows[row];
 const match=db.fieldLinks.find(rule=>rule.platform===platform&&rule.fields.includes(i)&&
    (!rule.name||key&&!key[3]&&key[0]===rule.name&&(rule.travel||key[2]!=="Международный")));
 if(key&&!key[3]){
  const field=db.pool[catalog.ids[row][i]];
  if(field[5].includes("Apple")||field[2]==="Omitted"&&field[4].includes("Справка Apple для ")){
   const book=catalog.tablet?db.tabletDirectory:db.directory;
   const item=book.facts[book.profiles[key[0]]];
   if(item&&field[4].includes("статья "+item.article+" ")&&field[4].includes(item.name)){
    const citation=tag("a",null,"Apple · услуги в сети "+item.name);
    citation.href="https://support.apple.com/en-us/"+item.article;citation.target="_blank";
    citation.rel="noopener noreferrer";return citation
   }
  }
 }
 return match?ref(match.source):null
}
// Older files are evidence about those exact releases, never defaults for
// the selected release. Do not mix devices, boards, bundled or unread files.
function kitOrigin(catalog,profile){
 if(catalog.tablet||!profile?.[3])return "";
 const [product]=catalog.key.split("/");
 const matches=db.kits.filter(r=>r.product===product&&r.name===profile[0]&&r.version===profile[1]&&
      r.hardware.toUpperCase()===catalog.hardware.toUpperCase());
 if(matches.length!==1)return "";
 return profile[0]+" "+profile[1]+" · из комплекта. При подготовке выпуска файлы совпали с пакетом из "+
     matches[0].release+" для этой модели. На устройстве может быть установлена другая версия ОС."
}
function otherReleases(catalog,row,i){
 const survey=db.survey,profile=catalog.rows[row];
 if(!profile||profile[3]||survey?.schema!==1||survey.columns[i]!==db.fields[i]||
    db.pool[catalog.ids[row][i]]?.[2]!=="Omitted"||catalog.tablet&&!db.tablet.includes(i))return null;
 const [product,build]=catalog.key.split("/");
 const choices=survey.series.filter(s=>s.product===product&&s.hardware.toUpperCase()===catalog.hardware.toUpperCase()&&s.scope.includes(build));
 if(choices.length!==1||choices[0].builds.includes(build))return null;
 const record=choices[0].rows[profile[0]];
 if(!Array.isArray(record)||record.length%2!==1)return null;
 let ix=record[0];
 for(let n=1;n<record.length;n+=2)if(i===record[n]){ix=record[n+1];break}
 const note=survey.notes[ix];
 return note?{title:note[0],text:note[1],found:ix!==record[0]}:null
}
function releaseNote(data){
 const panel=tag("aside","earlier"+(data.found?" withvalue":""));
 panel.append(tag("strong",null,data.title),tag("p",null,data.text));return panel
}
function cardValue(entry,withNotes=false,extraContext,guide,past){
 const wrap=tag("div","observed");
 const [raw,source,kind,keyText,why,extra]=entry;
 wrap.append(tag("span","val",raw));
 if(kind!=="Omitted")wrap.append(tag("span","kind",source));
 if(extra)wrap.append(tag("span","kind",extra));
 if(relatedSettings.has(entry))wrap.append(tag("span","kind",relatedSettings.get(entry)));
 const more=tag("details","detailkey");more.open=withNotes;
 more.append(tag("summary",null,"Источник"),tag("code",null,keyText),tag("p",null,why));
 if(past)more.append(releaseNote(past));
 if(guide)more.append(guide);
 if(extraContext){
  const btn=button("linkcmd","В других выпусках",extraContext);btn.setAttribute("aria-haspopup","dialog");more.append(btn)
 }
 wrap.append(more);return wrap
}
function disclosure(op,category,summary){
 const pane=tag("details",category),key=op.id+"/"+category;
 pane.append(tag("summary",null,summary));
 pane.open=expanded.has(key);
 pane.ontoggle=()=>{
  if(pane.isConnected){if(pane.open)expanded.add(key);else expanded.delete(key)}
 };
 return pane
}
function instructions(op,base){
 const info=op.manualApn,group=disclosure(op,"manual","APN по инструкции оператора"+(info.other?.some(r=>r.label.includes("MMS"))?" и настройки MMS":""));
 const warn=db.s[$("build").selectedIndex].scopeWarnings[op.id];
 if(warn)group.append(tag("p","tips warn manual-caution",warn));
 group.append(tag("p","note",info.scope));
 const baseApn=base?.values[14]?.split(" · ")[0];
 if(info.cellular&&baseApn&&baseApn!==info.cellular){
  group.append(tag("p","note distinct","В файле "+base.name+" указан "+baseApn+". Для ручного ввода оператор приводит "+info.cellular+". Сохраните работающие настройки. Не смешивайте поля из разных источников."))
 }
 const fields=tag("dl","addresses");
 function add(name,value){fields.append(tag("dt",null,name),tag("dd",null,value))}
 if(info.cellular)add("Сотовые данные · APN",info.cellular);
 if(info.modem)add("Режим модема · APN",info.modem);
 if(info.login!=null)add("Имя пользователя и пароль",info.login?info.login+" в обоих полях":"Оставьте оба поля пустыми");
 for(const row of info.other||[])add(row.label,row.value);
 const docs=tag("div","src");for(const id of info.refs)docs.append(ref(id));
 group.append(fields,docs);return group
}
function details(op,d){
 d.replaceChildren();
 const alternatives=operatorChoices(op);
 const current=alternatives.find(c=>c.key===choice[op.id])||alternatives[0];
 const a=file(op.native),b=file(current.key);
 const warning=op.alert;
 const top=tag("div","intro",op.base);d.append(top);
 if(warning)d.append(tag("div","tips red",warning));
 const tabs=tag("div","terms");
 alternatives.forEach((c,j)=>{
  let label=c.key?c.key.replace("@"," "):c.title;
  const pick=button("opt",label,()=>{
   choice[op.id]=c.key;details(op,d);d.querySelectorAll(".opt")[j].focus({preventScroll:true})
  });
  pick.title=c.title;press(pick,c===current);tabs.append(pick)
 });
 d.append(tabs);
 // A version-specific handbook reference may point to a portable file.
 // Open its own source instead of inserting it into a firmware comparison.
 for(const c of op.choices){
  const f=referencedFile(c.key);
  if(!f?.bundled||!c.key.includes("@"))continue;
  const catalog=db.catalogs[db.s[$("build").selectedIndex].atlas];
  if(catalog.tablet)continue;
  const id=f.name+"@"+f.version+"@kit";
  const link=tag("a","kit-action","Открыть в комплекте · "+f.name+" "+f.version);
  link.href="#"+new URLSearchParams({catalog:catalog.key,profile:id});
  link.onclick=e=>{
   if(e.ctrlKey||e.shiftKey||e.altKey||e.metaKey)return;
   e.preventDefault();openProfile(catalog,id)
  };
  d.append(link)
 }
 const box=tag("div","pair"),pro=tag("div","tips"),con=tag("div","tips warn");
 pro.append(tag("b",null,current.title),document.createTextNode(current.benefit));
 con.append(tag("b",null,"Что учесть"),document.createTextNode(current.risk));box.append(pro,con);d.append(box);
 const policy=tag("p","note policy");
 policy.append(tag("strong",null,"Звонки по Wi-Fi · "),document.createTextNode(op.voicePolicy));d.append(policy);
 for(const [label,body] of [["По отзывам",op.report],["Проверка на SIM",op.check]]){
  const line=tag("p","note");line.append(tag("strong",null,label+" · "),document.createTextNode(body));d.append(line)
 }
 if(op.manualApn)d.append(instructions(op,a));
 const references=disclosure(op,"references","Отзывы и источники · "+op.refs.length);
 const sources=tag("div","src");for(const id of op.refs)sources.append(ref(id));references.append(sources);d.append(references);
 if(!b&&current.key){
  const where=db.s[$("build").selectedIndex].title;
  const absent=tag("p","tips warn note absent",where+" · В этом каталоге отсутствует "+current.key.replace("@"," ")+". Другую версию программа не подставляет. Проверьте каталог своей модели в «Загрузках».");
  absent.setAttribute("role","status");d.append(absent);return
 }
 if(op.native&&!a){
  d.append(tag("p","tips warn note absent","Штатный "+op.native+" отсутствует в этом каталоге. Сравнение недоступно."));
  if(!b)return
 }
 if(!a&&!b){d.append(tag("p","note","Проверьте имя и версию на своей SIM. В примерах нет отдельного пакета под названием этого оператора."));return}
 const both=!!(a&&b);
 const scope=tag("div","comparison");
 const ui=tag("div","diffbar"),tbl=tag("table");
 const title=tag("h3");title.setAttribute("aria-live","polite");ui.append(title);
 const check=tag("input");check.type="checkbox";check.checked=only;
 if(both){
  const l=tag("label");l.append(check,document.createTextNode(" Только отличия"));ui.append(l);
  check.onchange=()=>{only=check.checked;populate()}
 }
 const controls=tag("div","options");
 const known=new Map();
 if(both){
  for(const entry of op.choices){
   const f=file(entry.key);
   if(f&&f!==a&&f!==b)known.set(entry.key,f)
  }
 }
 const extra=tag("select","extra");
 if(known.size){
  const preferred=extras[op.id];
  const empty=tag("option",null,"Сравнить два профиля");
  empty.value="";extra.append(empty);
  for(const [key,f] of known){
   const opt=tag("option",null,caption(f));opt.value=key;
   extra.append(opt)
  }
  extra.value=known.has(preferred)?preferred:"";
  extras[op.id]=extra.value;
  extra.onchange=()=>{extras[op.id]=extra.value;populate()};
  const label=tag("label","extrafield");
  label.append(tag("strong",null,"Третий профиль"),extra);controls.append(label)
 }else delete extras[op.id];
 const picker=tag("div","picks");
 picker.setAttribute("role","group");picker.setAttribute("aria-label","Какие настройки показать");
 const sections={"Все":db.order,"VoWiFi":[2,3,4,5,16,17],"5G":[7,8,9,10,19,23],"SMS":[11,12,23,24,27],
  "Раздача":[14,15],"Голос":[0,1,6,17,18,19,20,21],"MMS":[25,26]};
 for(const name of Object.keys(sections)){
  const pick=button("feature",name,()=>{section=name;populate()});picker.append(pick)
 }
 controls.append(picker);
 const firmware=tag("p","note");
 const hostsNote=tag("p","note","Адрес сервера проверки услуг указан в файле. Из этого нельзя заключить, что устройство подключалось к нему или передало данные.");
 const radio=tag("p","tips warn note","5G на МТС в России. Оператор указывает n1 и n79. Поддержка n78 в характеристиках iPhone сама по себе не подтверждает подключение. Смена профиля затрагивает и звонки по Wi-Fi.");
 const caveat=tag("div","tips warn note");caveat.setAttribute("role","status");
 const showAll=button("showall","Показать все значения",()=>{only=false;check.checked=false;populate();check.focus({preventScroll:true})});
 scope.append(controls,ui,firmware,hostsNote,radio,caveat,showAll,tbl);
 d.append(scope);
 function populate(){
  for(const btn of picker.children)press(btn,section===btn.textContent);
  const items=[a,b,known.get(extra.value)].filter(Boolean);
  const relevant=sections[section];
  const differs=i=>items.some(f=>distinct(f,items[0],i));
  const changes=relevant.filter(differs);
  const visible=both&&only?changes:relevant;
  const unknown=relevant.every(i=>items.every(f=>!direct(observed(f,i))));
  const policy=relevant.some(i=>items.some(f=>contextual(observed(f,i))));
  const ident=db.s[$("build").selectedIndex].title;
  title.textContent="Показано "+visible.length+" из "+relevant.length+
   (both&&!unknown?" · С отличиями "+changes.length:"");
   firmware.textContent=ident+" · Значения взяты из каталога Apple. Работа услуг зависит от устройства и сети.";
  radio.hidden=op.id!=="mts"||section!=="5G";
  hostsNote.hidden=!visible.includes(service)||!items.some(f=>f.values[service]?.includes("."));
  caveat.hidden=!unknown&&visible.length>0;
  caveat.textContent=unknown?"В этих строках нет явных значений из основного профиля или дополнения для модели. "+
   (policy?"Отдельно показаны общие правила или условия. ":"")+"По ним нельзя определить, работает ли услуга. Проверьте её на своей SIM.":
   visible.length?"":"В выбранных параметрах нет отличий. Фактическая работа сети может различаться.";
  tbl.hidden=visible.length===0;
  showAll.hidden=visible.length>0;
  tbl.replaceChildren();
  tbl.setAttribute("aria-label",op.name+" · "+ident+" · "+section);
  const head=tag("thead"),tr=tag("tr");
  for(const name of ["Параметр",...items.map(caption)]){
   const cell=tag("th",null,name);cell.scope="col";tr.append(cell)
  }
  head.append(tr);tbl.append(head);const tbody=tag("tbody");
  for(const i of visible){
   const row=tag("tr",differs(i)?"ch":"");
   const key=tag("th","parameter",db.fields[i]);key.scope="row";row.append(key);
   for(const f of items){
    const value=tag("td",distinct(f,items[0],i)?"different":"same");
    const label=tag("span","repeat",caption(f));label.setAttribute("aria-hidden","true");
    const group=db.catalogs[db.s[$("build").selectedIndex].atlas];
    const hit=group.ids.indexOf(refsByFile.get(f));
    value.append(label,cardValue(observed(f,i),false,hit<0?null:()=>timelines(group,[hit],i),fieldRef(group,hit,i),otherReleases(group,hit,i)));
    row.append(value)
   }
   tbody.append(row)
  }
  tbl.append(tbody)
 }
 populate()
}
function render(){
 comparison.replaceChildren();
 let hits=0;
 const terms=profileTerms($("q").value);
 db.ops.filter(op=>found(op,terms)).forEach(op=>{
  const [rec,why,caution]=db.brief[op.id];
  const base=file(op.native),alt=file(rec),qty=count(base,alt);
  const el=tag("div","net");el.dataset.id=op.id;
  const s=button("grid selectnet",null,()=>{
   const before=op.id===selected;
   selected=before?"":op.id;render();
   const active=comparison.querySelector('[data-id="'+op.id+'"] .selectnet');
   active.focus({preventScroll:true});
   const r=active.getBoundingClientRect();
   if(!before||r.top<0||r.bottom>innerHeight)active.scrollIntoView({block:"start"})
  });
  s.setAttribute("aria-expanded",String(op.id===selected));
  s.setAttribute("aria-controls","network-"+op.id);
  const brand=textcell("company");
  const img=tag("img","logo");img.src=db.logos[op.id];img.alt="";
  const name=tag("span");name.append(tag("b",null,op.name),tag("small",null,op.country));brand.append(img,name);
  const native=textcell("native"),start=textcell("start");
  const apn=base?base.values[14].split(" · ")[0]:"Справочно · "+op.apn;
  native.append(textcell("compactlabel","Профиль и APN"),document.createTextNode(base?caption(base):op.native||"Уточнить на SIM"),tag("small",null,apn));
  start.append(textcell("compactlabel","С чего начать"),textcell(rec&&alt?"pill":"pill stay",!rec?"Оставить свой":alt?caption(alt):"Вне этого каталога"));
  if(qty!==null)start.append(textcell("second","Различий  "+qty+" из "+db.fields.length));
  const benefit=textcell("benefit"),risk=textcell("risk");
  benefit.append(textcell("compactlabel","Зачем"),document.createTextNode(why));
  risk.append(textcell("compactlabel","Что учесть"),document.createTextNode(caution));
  s.append(brand,native,start,benefit,risk,textcell("caret"));
  const d=tag("div","detail");d.setAttribute("role","region");d.setAttribute("aria-label",op.name);d.id="network-"+op.id;d.hidden=op.id!==selected;
  if(!d.hidden)details(op,d);
  el.append(s,d);comparison.append(el);hits++
 });
 $("nothing").hidden=hits!==0;
 $("count").textContent=hits+" из "+db.ops.length;
}
for(const [i,s] of db.s.entries()){
 const option=tag("option",null,s.title);option.value=i;option.selected=i===db.start;$("build").append(option)
}
for(const b of document.querySelectorAll(".flagset button"))b.onclick=()=>{
 mode=b.textContent;for(const x of b.parentElement.children)press(x,b===x);selected="";render()
};
$("build").onchange=()=>{
 $("missingProfile").hidden=true;
 render();
 if(atlasReady){
  $("catalog").value=String(db.s[$("build").selectedIndex].atlas);
  loadAtlas()
 }
};
$("q").oninput=()=>{selected="";render()};
$("reset").onclick=()=>{$("q").value="";document.querySelector(".flagset button").click();$("q").focus()};
render();

// Full catalogue, with independent choices. No operator list is mutated.
let atlasReady=false,marketReady=false;
function switchGuide(id){
 $("missingProfile").hidden=true;
 const fromAtlas=!$("atlasView").hidden;
 for(const el of ["ops","atlas","market"]){
  const on=el===id;$(el+"View").hidden=!on;press($(el),on)
 }
 if(id==="atlas"&&!atlasReady){startAtlas();atlasReady=true}
 if(id==="market"&&(!marketReady||fromAtlas)){
  const tablet=Boolean(fromAtlas&&which?.tablet);
  if(!marketReady||$("marketPad").getAttribute("aria-pressed")!==String(tablet))startMarket(tablet);
  marketReady=true
 }
}
for(const id of ["ops","atlas","market"])$(id).onclick=()=>switchGuide(id);
function words(what){return what.trim().split(/\s+/).map(query).filter(Boolean)}
function fullTitle(row){return row[0]+" "+row[1]+(row[3]?" · В комплекте":"")}
function addOption(el,text,val){
 const opt=tag("option",null,text);opt.value=String(val);el.append(opt)
}
let activeRows=[],rowLists=[],catalogSearch=[],which=null,sourceRows=[],kitMode=false;
const national=new Map(db.ops.filter(c=>c.native).map(c=>[c.native,c.name+" "+c.aliases]));
function startAtlas(){
 const select=$("catalog");
 db.catalogs.forEach((c,i)=>addOption(select,c.title,i));
 select.value=String(db.s[$("build").selectedIndex].atlas);
 for(let slot=0;slot<3;slot++){
  const heading=tag("label","selcap",["Профиль","Сравнить с","Третий профиль"][slot]);
  const pick=tag("select");pick.id="reading"+slot;rowLists.push(pick);heading.append(pick);$("picks").append(heading);
  pick.onchange=()=>{
    const id=pick.value===""?-1:Number(pick.value);
    if(id===-1?slot===0:!sourceRows.includes(id))return;
    activeRows[slot]=id;
   if(activeRows[1]<0)activeRows[2]=-1;
   renderPicks()
  }
 }
 select.onchange=()=>loadAtlas();
 $("sourceApple").onclick=()=>{if(kitMode)loadAtlas(false)};
 $("sourceKit").onclick=()=>{if(!kitMode)loadAtlas(true)};
 $("filterFile").oninput=()=>renderPicks(false);
 $("qField").oninput=renderMatrix;
 $("notes").onchange=()=>{
  for(const d of $("allFacts").querySelectorAll(".detailkey"))d.open=$("notes").checked
 };
 $("delta").onchange=renderMatrix;
 loadAtlas()
}
function loadAtlas(kit=false,exact=-1){
 $("missingProfile").hidden=true;
 const next=db.catalogs[Number($("catalog").value)];
 const changed=which!==next;
 const previous=which&&!kitMode&&!kit&&exact<0?activeRows.map(i=>which.rows[i]):[];
 if(which&&which.tablet!==next.tablet){
  // A phone-only field such as SMS over Wi-Fi cannot be shown on a tablet.
  $("qField").value="";$("delta").checked=false;
 }
 which=next;
 const bundled=which.tablet?0:which.rows.filter(row=>row[3]).length;
 kitMode=kit&&bundled>0;
 // Keep original positions. Readings, topic links and geography use those indices.
 sourceRows=which.rows.map((r,n)=>n).filter(n=>Boolean(which.rows[n][3])===kitMode);
 $("sources").hidden=bundled===0;
 press($("sourceApple"),!kitMode);press($("sourceKit"),kitMode);
 if(changed||exact>=0)$("filterFile").value="";
 if(exact>=0)$("qField").value="";
 catalogSearch=which.rows.map(r=>query(fullTitle(r)+" "+r[2]+" "+(national.get(r[0])||"")));
 activeRows=[0,1,2].map(n=>{
  const before=previous[n];if(!before)return -1;
  const matches=sourceRows.filter(i=>which.rows[i][0]===before[0]);
  return matches.find(i=>which.rows[i][1]===before[1])??(matches.length===1?matches[0]:-1)
 });
 if(sourceRows.includes(exact))activeRows=[exact,-1,-1];
 if(previous.length){
  // When one of the compared profiles disappears, keep each remaining
  // unique match in the user's order, even after a gap in the middle.
  const available=[...new Set(activeRows.filter(i=>i>=0))];
  activeRows=[...available,-1,-1,-1].slice(0,3)
 }
 if(activeRows[0]<0){
   const terms=profileTerms($("filterFile").value);
   const hit=terms.length?sourceRows.find(i=>profileHit(catalogSearch[i],terms)):undefined;
   const standard=kitMode?undefined:[...national.keys()].map(name=>sourceRows.find(i=>which.rows[i][0]===name)).find(n=>n!==undefined);
   activeRows=[hit??standard??sourceRows[0],-1,-1]
 }
 if(activeRows[1]===activeRows[0])activeRows[1]=-1;
 if(activeRows[1]<0||activeRows.slice(0,2).includes(activeRows[2]))activeRows[2]=-1;
 renderPicks(true,changed?previous:[])
}
// Retain a unique operator across releases, but make version changes and
// dropped comparison slots visible in the existing live status region.
function sourceSummary(previous){
 const en=/^en(?:-|$)/i.test(document.documentElement.lang);
 const count=sourceRows.length;
 if(kitMode)return en?
  "Profiles included with CarrierPrism — "+count+". Versions may differ from the firmware.":
  "Профилей в комплекте CarrierPrism — "+count+". Их версии могут отличаться от файлов в прошивке.";
 const notes=[(en?"Apple catalog profiles — ":"Профилей в каталоге Apple — ")+count+"."];
 const versions=[],removed=[];
 previous.forEach((old,slot)=>{
  if(!old||old[3])return;
  const now=activeRows.map(i=>which.rows[i]).find(r=>r&&r[0]===old[0]),label=old[0]+" "+old[1];
  if(!now&&slot!==0){removed.push(label);return}
  if(!now){
   const initial=which.rows[activeRows[0]];
   if(!initial){removed.push(label);return}
   const next=initial[0]+" "+initial[1];
   notes.push(en?label+" is unavailable in this build. Now showing "+next+".":
    "В этой сборке нет "+label+". Выбран "+next+".");
  }else if(now[1]!==old[1])versions.push(label+" → "+now[1])
 });
 if(versions.length)notes.push((en?"Versions changed in this build · ":"Версии в новой сборке изменились · ")+versions.join(", ")+".");
 if(removed.length)notes.push((en?"Removed from the comparison · ":"Из сравнения убраны · ")+removed.join(", ")+".");
 return notes.join(" ")
}
function renderPicks(refresh=true,previous=[]){
 if(refresh)$("sourceInfo").textContent=sourceSummary(previous);
 const terms=profileTerms($("filterFile").value);
 const available=sourceRows.filter(n=>profileHit(catalogSearch[n],terms));
 // Filtering never silently replaces a selected file.
 for(const [k,pick] of rowLists.entries()){
  const idx=activeRows[k];pick.replaceChildren();
  if(k>0)addOption(pick,k===1?"Добавить второй":"Добавить третий","");
  if(idx>=0&&!available.includes(idx))addOption(pick,fullTitle(which.rows[idx])+" · выбран",idx);
  for(const n of available){
   if(activeRows.includes(n)&&n!==idx)continue;
   const r=which.rows[n];
   addOption(pick,fullTitle(r)+" · "+r[2],n)
  }
  pick.value=idx<0?"":String(idx);
  pick.disabled=k>=sourceRows.length||k===2&&activeRows[1]<0
 }
 const info=$("pickStatus"),quick=$("quickFiles");
 quick.hidden=!terms.length;quick.replaceChildren();
 if(terms.length){
  info.textContent=available.length?"Найдено "+available.length+" из "+sourceRows.length+". Выбранные профили сохранены.":
   (kitMode?"Нет совпадений в комплекте.":"Нет совпадений в этой сборке.")+" Прежний выбор сохранён. Проверьте название или выберите другой источник.";
  const more=activeRows.indexOf(-1);
  const title=button("clearquery","Очистить поиск",()=>{$("filterFile").value="";renderPicks();$("filterFile").focus()});
  quick.append(title);
  for(const id of available.slice(0,4)){
   const file=which.rows[id],name=fullTitle(file),choice=tag("div","matchname");
   choice.append(tag("strong",null,name),tag("span","countrytag",file[2]));
   const line=tag("div","hitline");line.append(choice);quick.append(line);
   if(activeRows.includes(id))line.append(tag("span","selectedfile","В таблице"));
   else {
    function pick(slot){
      if(!quick.contains(line)||!sourceRows.includes(id))return;
     if(slot===0)activeRows=[id,-1,-1];else activeRows[slot]=id;
     $("filterFile").value="";$("qField").value="";renderPicks();rowLists[slot].focus({preventScroll:true})
    }
    const show=button("onefile","Открыть",()=>pick(0));
    show.setAttribute("aria-label","Открыть отдельно "+name);line.append(show);
    if(more>0){
     const add=button("morefiles","Сравнить",()=>pick(more));
     add.setAttribute("aria-label","Добавить к сравнению "+name);line.append(add)
    }
   }
  }
  if(available.length>4)quick.append(tag("span","morehits","Все совпадения доступны в списках ниже."))
 }
 // Changing the search alone must not tear down the displayed table,
 // close individual explanations or move the viewport to the top.
 if(refresh){scopeTools();renderMatrix()}
}
// Keys point to exact file versions. An explicit @kit suffix never falls back
// to Apple. A legacy name@version reference prefers Apple if both exist.
function exactProfile(catalog,key){
 const parts=key.split("@");
 if(!parts[0]||!parts[1]||!(parts.length===2||parts.length===3&&parts[2]==="kit"))return -1;
 const matches=[];
 catalog.rows.forEach((row,n)=>{
  if(row[0]===parts[0]&&row[1]===parts[1]&&!(row[3]&&catalog.tablet))matches.push(n)
 });
 const desired=parts.length===3||!matches.some(n=>!catalog.rows[n][3]);
 const ids=matches.filter(n=>Boolean(catalog.rows[n][3])===desired);
 return ids.length===1?ids[0]:-1
}
function openProfile(catalog,key){
 const id=exactProfile(catalog,key);
 if(id<0){
  if(!/^[A-Za-z0-9._+-]{1,96}@[0-9.]{1,32}(@kit)?$/.test(key))return;
  const note=$("missingProfile");
  const requested=key.replace(/@kit$/,"").replace("@"," ")+(key.endsWith("@kit")?" из комплекта":"");
  note.textContent=catalog.title+" · В этом каталоге отсутствует "+requested+". Прежний выбор сохранён.";
  note.hidden=false;note.scrollIntoView({block:"nearest"});return
 }
 switchGuide("atlas");
 $("catalog").value=String(db.catalogs.indexOf(catalog));
 loadAtlas(Boolean(catalog.rows[id][3]),id);
 $("reading0").focus({preventScroll:true});
 $("picks").scrollIntoView({block:"center"})
}
function profileLink(){
 $("missingProfile").hidden=true;
 const hash=location.hash.slice(1);
 if(!hash||hash.length>320)return;
 const fields=new URLSearchParams(hash);
 const catalog=fields.has("catalog")?db.catalogs.find(c=>c.key===fields.get("catalog")):
  which||db.catalogs[db.s[$("build").selectedIndex].atlas];
 if(!catalog||fields.getAll("catalog").length>1||fields.getAll("profile").length>1)return;
 let key=fields.get("profile");
 if(key===null){
  if(hash.includes("="))return;
  try{key=decodeURIComponent(hash)}catch{return}
 }
 openProfile(catalog,key)
}
// The same compact topics are emitted by the desktop reader. They are
// independent of the text filter and never change which columns are selected.
let shelfKey="";
function renderTopics(selected){
 const shelf=$("profileTopics");
 const key=which.key+"|"+selected.join(",");
 if(shelfKey===key)return;
 shelfKey=key;shelf.replaceChildren();shelf.hidden=true;
 if(!selected.length)return;
 const items=selected.map(id=>({name:fullTitle(which.rows[id]),topics:which.topics[id].map(i=>db.briefs[i])}));
 const nav=tag("div","topics-nav"),body=tag("div","topics-body");
 body.id="topicBody";body.hidden=true;body.setAttribute("aria-live","polite");
 nav.setAttribute("role","group");nav.setAttribute("aria-label","Быстрый просмотр");
 let opened=null;
 for(const row of [14,30,12,15,0]){
  const records=items.map(x=>[x.name,x.topics.find(t=>t[0]===row)]).filter(x=>x[1]);
  if(!records.length)continue;
  const caption=row===30&&records.some(x=>x[1][1]==="eSIM")?"eSIM":records[0][1][1];
  const control=button("geochip",caption,()=>{
   const collapse=opened===control;
   if(opened)opened.setAttribute("aria-expanded","false");
   opened=null;body.replaceChildren();body.hidden=true;
   if(collapse)return;
   opened=control;control.setAttribute("aria-expanded","true");
   if(records.length<items.length)body.append(tag("p","note","Подтверждённые сведения есть для "+records.length+" из "+items.length+
    " профилей. Для остальных доступность услуги уточните у оператора."));
   const cells=tag("div","topic-cells");
   for(const [name,q] of records){
    const box=tag("article","topic-item");
    box.append(tag("h3",null,name));
    if(q[3])box.append(tag("strong",null,"В профиле"),tag("p",null,q[3]));
    if(q[4]){
     const link=ref(q[5]);
     box.append(tag("strong",null,"Для SIM этой сети"),tag("p",null,q[4]),link)
    }
    cells.append(box)
   }
   body.append(cells);body.hidden=false;
   // Reveal only the hidden portion, preserving the control and the page focus.
   if(shelf.getBoundingClientRect&&typeof window!=="undefined"&&window.scrollBy){
    const area=shelf.getBoundingClientRect();
    const distance=Math.min(area.top-12,area.bottom-window.innerHeight+16);
    if(distance>1)window.scrollBy({top:distance,behavior:window.matchMedia?.("(prefers-reduced-motion: reduce)").matches?"instant":"smooth"})
   }
  });
  control.setAttribute("aria-expanded","false");control.setAttribute("aria-controls","topicBody");
  control.title=records[0][1][2]+" Нажмите ещё раз, чтобы свернуть.";nav.append(control)
 }
 if(nav.childElementCount===0)return;
 shelf.append(nav,body);shelf.hidden=false
}
function renderMatrix(){
 const host=$("allFacts");host.replaceChildren();
 const selected=activeRows.filter(id=>id>=0),eligible=selected.length>1;
 renderTopics(selected);
 $("delta").disabled=!eligible;
 if(!eligible)$("delta").checked=false;
 const terms=words($("qField").value),indices=which.tablet?db.tablet:db.order;
 const rows=[],head=tag("thead"),tr=tag("tr");
 const fits=(id,notes=false)=>{
  if(!terms.length)return true;
  const text=query(db.fields[id]+" "+selected.map(n=>{
   const v=db.pool[which.ids[n][id]];
   return [v[0],v[1],v[3],v[5],relatedSettings.get(v)||"",notes?v[4]:""].join(" ")
  }).join(" "));
  return terms.every(t=>text.includes(t))
 };
 const byNote=terms.length>0&&!indices.some(id=>fits(id));
 for(const name of ["Параметр",...selected.map(i=>fullTitle(which.rows[i]))]){
  const h=tag("th",null,name);h.scope="col";tr.append(h)
 }
 head.append(tr);
 for(const id of indices){
  const cells=selected.map(n=>db.pool[which.ids[n][id]]);
  const stamp=r=>[r[2],r[0],r[1],r[5].startsWith("В гиде ·")?"":r[5]].join("|");
  const changed=cells.some(r=>stamp(r)!==stamp(cells[0]));
  if($("delta").checked&&!changed)continue;
  if(!fits(id,byNote))continue;
  const line=tag("tr",changed?"ch":"");
  const col=tag("th","parameter",db.fields[id]);col.scope="row";line.append(col);
  cells.forEach((entry,k)=>{
   const td=tag("td",stamp(entry)===stamp(cells[0])?"same":"different");
   const small=tag("span","repeat",fullTitle(which.rows[selected[k]]));
   small.setAttribute("aria-hidden","true");
   td.append(small,cardValue(entry,$("notes").checked||byNote,()=>timelines(which,[selected[k]],id),fieldRef(which,selected[k],id),otherReleases(which,selected[k],id)));line.append(td)
  });
  rows.push(line)
 }
 const scope=kitMode?"Комплект CarrierPrism · "+which.title:which.title;
 const summary=[scope+" · Показано "+rows.length+" из "+indices.length+
  (which.tablet?" · только функции мобильных данных":"")];
 if(byNote&&rows.length)summary.push("Совпадение в пояснениях");
 if(eligible)summary.push("Учитываются также источники и связанные настройки");
 if(which.verifiedWith)summary.push("Пакеты сверены с каталогом «"+which.verifiedWith+"». Правила ОС взяты из выбранной сборки");
 const receipts=selected.map(id=>kitOrigin(which,which.rows[id])).filter(Boolean);
 $("howMany").textContent=[summary.join(". ")+".",...receipts].join(" ");
 if(!rows.length){
  const reset=button("showall","Сбросить условия",()=>{$("delta").checked=false;$("qField").value="";renderMatrix();$("qField").focus()});
  host.append(tag("p","note",$("delta").checked?"В этом наборе нет отличий.":"По запросу нет совпадений."),reset);return
 }
 const table=tag("table"),body=tag("tbody");
 table.setAttribute("aria-label","Параметры · "+scope);body.append(...rows);table.append(head,body);host.append(table)
}
function openResearch(title){
 const modal=$("research"),body=$("researchBody");
 $("researchTitle").textContent=title;
 body.replaceChildren();body.scrollTop=0;
 if(!modal.open)modal.showModal();
 return body
}
$("endResearch").onclick=()=>$("research").close();
$("research").onclose=()=>$("researchBody").replaceChildren();
function homeText(catalog,id){
 const found=catalog.homes?.[id],book=db.countries.directory;
 if(Number.isInteger(found))return book.items[found].label;
 if(typeof found==="string")return book.codes[found]+" по коду сети";
 return ""
}
function scopeTools(){
 const ids=activeRows.filter(i=>i>=0),groups=ids.map(i=>[which.rows[i][0],homeText(which,i)]).filter(x=>x[1]);
 $("regionFiles").hidden=!which.homes;
 $("fileScope").textContent=!which.homes?"Для этой сборки отдельно сверены файлы России и Беларуси. Общего списка стран в примере нет.":
  groups.length?groups.map(([name,region])=>name+" · "+region).join("   /   "):
  "В этих профилях нет однозначной ссылки на страну. Доступны региональные файлы прошивки."
}
function timelines(catalog,ids,first){
 const body=openResearch("По выпускам ОС");
 const scope=tag("p","quiet",catalog.title);
 const select=tag("select"),entry=tag("select");
 const filters=tag("div","time-controls");
 const option=(caption,control)=>{const label=tag("label","selcap",caption);label.append(control);filters.append(label)};
 option("Профиль",select);option("Параметр",entry);
 ids.forEach((v)=>addOption(select,fullTitle(catalog.rows[v]),v));
 const fields=catalog.tablet?db.tablet:db.order;
 for(const i of fields)addOption(entry,db.fields[i],i);
 if(fields.includes(first))entry.value=String(first);
 const totals=tag("p","res-count"),helper=tag("p","quiet");
 totals.setAttribute("role","status");
 const grid=tag("div","chronology");
 const foot=tag("p","quiet","В списке выше — исходные примеры для той же платформы. Один файл может входить в несколько прошивок. Значения из другой версии не переносятся.");
 const past=tag("div","time-evidence");
 body.append(scope,filters,past,totals,helper,grid,foot);
 function load(){
  const index=Number(select.value),row=catalog.rows[index],slot=Number(entry.value),samples=[];
  for(const sample of db.catalogs){
   if(sample.tablet!==catalog.tablet||sample.verifiedWith)continue;
   const hit=sample.rows.findIndex(r=>r[0]===row[0]&&!r[3]);
   if(hit<0)continue;
   const r=db.pool[sample.ids[hit][slot]];
   samples.push({edition:sample,position:hit,value:r,current:!row[3]&&sample===catalog&&row[1]===sample.rows[hit][1]})
  }
  grid.replaceChildren();
  const extra=otherReleases(catalog,index,slot);
  past.replaceChildren();past.hidden=!extra;
  if(extra)past.append(releaseNote(extra));
  const actual=samples.filter(s=>direct(s.value)).length;
  totals.textContent="Прямое значение в профиле или дополнении для модели · "+actual+" из "+samples.length;
  const note=row[3]?"Выбран комплектный файл. Ниже отдельно показаны одноимённые пакеты прошивок.":
    catalog.verifiedWith?"Файлы вашего выпуска совпали с первичным примером «"+catalog.verifiedWith+"». Повторно их не считаем.":"";
  helper.textContent=note;helper.hidden=!note;
  if(!samples.length){
   grid.append(tag("p","quiet","В исходных каталогах для этой платформы нет одноимённого профиля прошивки."));return
  }
  samples.sort((a,b)=>Number(b.current)-Number(a.current)||Number(direct(b.value))-Number(direct(a.value))||
    b.edition.title.split(" · ").at(-1).localeCompare(a.edition.title.split(" · ").at(-1),"ru",{numeric:true})||
    a.edition.title.localeCompare(b.edition.title,"ru",{numeric:true}));
  for(const item of samples){
   const {edition:c,position:n,value:r,current}=item;
   const box=tag("section","res-row"+(current?" current":""));
   const heading=tag("div","res-heading");
   heading.append(tag("strong",null,c.title),tag("span","quiet",fullTitle(c.rows[n])));
   if(current)heading.append(tag("span","location-badge","Выбранный выпуск"));
   const fact=tag("div","res-fact");
   const note=r[5]&&!r[5].startsWith("В гиде ·")?r[5]:"";
   fact.append(tag("strong",direct(r)?"confirmed":"",r[0]));
   if(r[2]!=="Omitted"||!note)fact.append(tag("span","quiet",r[2]==="Omitted"?"В профиле отдельно не задано":r[1]));
   if(note)fact.append(tag("span","quiet",note));
   box.append(heading,fact);grid.append(box)
  }
 }
 select.onchange=entry.onchange=load;load()
}
$("compareHistory").onclick=()=>timelines(which,activeRows.filter(i=>i>=0));
function policyRows(region,tablet){
 const {policy,extra,directory}=db.countries;
 if(tablet||!Object.hasOwn(policy,region.key))return [];
 const [flags,more]=policy[region.key],rows=[];
 const columns=[[0,"IMSConfig.Voice.EnableVolteByDefault"],[1,"ShowVolteSwitch"],
  [2,"IMSConfig.EnableWiFiCallingWithoutEntitlement"],[7,"Enable5GByDefault"],
  [8,"Enable5GAutoByDefault"],[9,"Show5GSwitch"]];
 for(const [n,path] of columns){
  if(flags[n]==="1"||flags[n]==="0")rows.push([db.fields[n],path,flags[n]==="1"])
 }
 for(const [i,name] of ["Входящий роуминг в 5G NSA","Wi-Fi-звонки в авиарежиме"].entries()){
  if(more[i]==="+"||more[i]==="-")rows.push([name,extra[i],more[i]==="+"])
 }
 if(directory.highDataOff.includes(region.key))rows.push(["Меню увеличенного расхода данных","ShowHighDataModeSwitch",false]);
 return rows
}
function showRegions(){
 if(!which.homes)return;
 const body=openResearch("Региональные настройки"),book=db.countries.directory;
 const links=activeRows.filter(i=>i>=0).map(i=>which.homes[i]).filter(Number.isInteger);
 const entries=book.items.map((row,id)=>{
  const facts=policyRows(row,which.tablet);
  const keys=query([row.label,row.key,"com.apple."+row.key,row.key+".bundle",...row.codes,...row.codes.map(c=>book.codes[c]),...row.carriers,...facts.flat()].join(" "));
  return {row,id,facts,keys}
 }).sort((a,b)=>a.row.label.localeCompare(b.row.label,"ru"));
 const limit=entries.filter(item=>item.facts.length).length;
 body.append(tag("strong","research-intro",which.title),
  tag("p","quiet",which.tablet?"Проверено "+entries.length+" региональных файлов. Девять выбранных правил VoLTE, VoWiFi и 5G в них отдельно не заданы.":
  "Из "+entries.length+" региональных файлов в "+limit+" есть правила VoLTE, VoWiFi или 5G. Они относятся к прошивке. Поддержку услуги на вашей SIM определяет оператор."));
 const q=tag("input");q.type="search";q.maxLength=110;q.placeholder="Россия, 250, CY или авиарежим";
 const label=tag("label","selcap","Страна, файл, код сети или параметр");label.append(q);
 const chips=tag("div","geo-tabs"),tools=[],nav=tag("div","res-nav"),matches=tag("p","quiet"),results=tag("div","geo-cards");
 matches.setAttribute("role","status");
 let mode=links.length?"home":"all",offset=0;
 const limitPage=6;
 const prev=button("linkcmd","Назад",()=>move(-limitPage)),next=button("linkcmd","Далее",()=>move(limitPage));
 nav.append(matches,prev,next);
 function chip(text,key){
  const b=button("geochip",text,()=>{
   mode=key===mode?"all":key;q.value="";offset=0;paint()
  });
  tools.push([b,key]);chips.append(b)
 }
 chip("Все","all");if(links.length)chip("Из профиля","home");
 if(limit)chip("С правилами","facts");
 chip("Россия","Russia");chip("Беларусь","Belarus");
 body.append(label,chips,nav,results,tag("p","quiet","HomeBundleIdentifier связывает профиль с файлом региона. Страна SIM и местоположение телефона могут быть другими."));
 function move(n){
  offset+=n;paint();body.scrollTop=0;
  if(n>0&&next.disabled)prev.focus();
  if(n<0&&prev.disabled)next.focus()
 }
 function paint(){
  const raw=q.value.trim(),iso=raw.toUpperCase(),terms=words(raw);
  const found=entries.filter(({id,row,facts,keys})=>{
   if(mode==="home"&&!links.includes(id)||mode==="facts"&&!facts.length)return false;
   if(mode!=="home"&&mode!=="facts"&&mode!=="all"&&row.key!==mode)return false;
   if(/^(?:[0-9]{3}|[0-9]{5,6})$/.test(raw))return row.carriers.includes(raw);
   if(/^[A-Z]{2}$/.test(iso)&&Object.hasOwn(book.codes,iso))return row.codes.includes(iso);
   return terms.every(t=>keys.includes(t))
  });
  tools.forEach(([b,key])=>press(b,mode===key));
  results.replaceChildren();
  prev.hidden=next.hidden=found.length<=limitPage;
  prev.disabled=offset===0;next.disabled=offset+limitPage>=found.length;
  matches.textContent=found.length<=limitPage?"Найдено файлов · "+found.length:
   "Файлы "+(offset+1)+"–"+Math.min(offset+limitPage,found.length)+" из "+found.length;
  if(!found.length)results.append(tag("p","quiet","Совпадений нет. Измените запрос или выберите «Все»."));
  for(const {row,id,facts} of found.slice(offset,offset+limitPage)){
   const tile=tag("section","geo-card");
   const title=row.key==="Unknown"?"Служебное правило для неопределённого региона":row.label;
   tile.append(tag("h3",null,title));
   if(links.includes(id))tile.append(tag("span","location-badge","Из профиля · com.apple."+row.key));
   tile.append(tag("p","quiet",[row.key+".bundle",...row.codes].join(" · ")));
   if(row.carriers.length)tile.append(tag("p","quiet","Коды в файле · "+row.carriers.join(", ")));
   if(row.codes.length>1)tile.append(tag("p","quiet",row.codes.map(c=>book.codes[c]).join(" · ")));
   if(!facts.length&&!which.tablet)tile.append(tag("p","quiet","По девяти проверенным правилам отдельных значений в файле нет."));
   for(const [name,path,on] of facts){
    const row=tag("div","geo-setting");
    const param=tag("span",null,name);param.append(tag("code",null,path));
    row.append(param,tag("strong",on?"confirmed":"",on?"Включено":"Выключено"));tile.append(row)
   }
   if(facts.some(row=>row[0]===db.fields[2]&&!row[2]))tile.append(tag("p","quiet","Для звонков по Wi-Fi может потребоваться проверка услуги у оператора. Это не запрет звонков."));
   results.append(tile)
  }
 }
 q.oninput=()=>{offset=0;mode="all";paint()};paint();q.focus({preventScroll:true})
}
$("regionFiles").onclick=showRegions;

function startMarket(tablet=false){
 const dbNet=tablet?db.tabletDirectory:db.directory;
 $("marketPhone").onclick=()=>{if(tablet)startMarket(false)};
 $("marketPad").onclick=()=>{if(!tablet)startMarket(true)};
 press($("marketPhone"),!tablet);press($("marketPad"),tablet);
 $("marketTitle").textContent="Справочник Apple для "+(tablet?"iPad Wi-Fi + Cellular":"iPhone")+" · "+
  "сетей — "+dbNet.facts.length+", стран и территорий — "+Object.keys(dbNet.markets).length+"."+
  (tablet?" Для звонков по Wi-Fi на устройствах iCloud нужен связанный iPhone.":"");
 const offers={v:"VoLTE",w:"Вызовы по Wi-Fi",5:"5G",l:"LTE",p:"Режим модема",m:"Визуальная почта",
 e:"eSIM",r:"RCS",f:"FaceTime по сотовой сети",c:"Звонки по Wi-Fi на устройствах iCloud",s:"Спутниковые функции оператора",h:"Handoff для iPhone",i:"iMessage",q:"Режим модема может потребовать подписку",u:"Снятие операторской блокировки"};
 const linked=new Map();
 for(const [name,index] of Object.entries(dbNet.profiles)){
  if(!linked.has(index))linked.set(index,[]);
  linked.get(index).push(name)
 }
 const lookup=dbNet.facts.map((r,i)=>{
  const title=r.name+" · "+dbNet.markets[r.code];
  const services=Array.from("vw5lpmerfcshiqu").filter(k=>r.offers.includes(k)).map(k=>offers[k]).join(" · ");
  const names=(linked.get(i)||[]).join(" · ");
  const terms=query([title,r.code,services,names,(linked.get(i)||[]).map(n=>national.get(n)||"").join(" "),r.offers.includes("w")?"VoWiFi вайфай":"",/[pq]/.test(r.offers)?"раздача hotspot":""].join(" "));
  return {r,title,services,names,terms,i}
 });
 function rank(row){return row.r.code==="RU"?0:row.r.code==="BY"?1:2}
 const compare=new Intl.Collator("ru",{sensitivity:"base"});
 lookup.sort((a,b)=>rank(a)-rank(b)||compare.compare(dbNet.markets[a.r.code],dbNet.markets[b.r.code])||compare.compare(a.title,b.title));
 let idx=0;const limit=12;
 function browse(step){
  const key=$("network").value.trim(),tokens=words(key);
  const hits=Object.hasOwn(dbNet.profiles,key)?lookup.filter(el=>el.i===dbNet.profiles[key]):
   lookup.filter(row=>tokens.every(t=>row.terms.includes(t)));
  idx=Math.max(0,Math.min(idx+step*limit,Math.floor((hits.length-1)/limit)*limit));
  $("mBack").disabled=idx===0;$("mNext").disabled=idx+limit>=hits.length;
  $("mCount").textContent=hits.length?hits.length===1?"Найдена одна сеть":"Показаны "+(idx+1)+"–"+Math.min(hits.length,idx+limit)+" из "+hits.length:"Совпадений нет. Проверьте устройство, страну и условия поиска. В справочнике Apple перечислены не все сети.";
  const host=$("networks");host.replaceChildren();
  for(const item of hits.slice(idx,idx+limit)){
   const tile=tag("article","netcard"),service=tag("p","marketservices",item.services);
   tile.append(tag("h3",null,item.title),service);
   if(item.names)tile.append(tag("p","note",item.names));
   const date=new Date(dbNet.dates[item.r.article]+"T00:00:00Z").toLocaleDateString("ru-RU",{year:"numeric",month:"long",day:"numeric",timeZone:"UTC"});
   const link=tag("a",null,"Apple · "+date+" ↗");link.target="_blank";link.rel="noopener noreferrer";
   link.href="https://support.apple.com/en-us/"+item.r.article;tile.append(link);host.append(tile)
  }
 }
 $("mBack").onclick=()=>browse(-1);$("mNext").onclick=()=>browse(1);
 $("network").oninput=()=>{idx=0;browse(0)};browse(0)
}
if(typeof window!=="undefined"&&window.addEventListener){
 window.addEventListener("hashchange",profileLink);profileLink()
}
