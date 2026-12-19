"use strict";
const $=id=>document.getElementById(id);
const db=JSON.parse($("records").textContent);
const comparison=$("items");
let mode="Все",selected="",choice={},only=true;
function tag(name,cl,text){const el=document.createElement(name);if(cl)el.className=cl;if(text!==undefined)el.textContent=text;return el}
function textcell(c,t){return tag("span",c,t)}
function button(c,t,call){const el=tag("button",c,t);el.type="button";el.onclick=call;return el}
function press(b,on){b.setAttribute("aria-pressed",String(on))}
function query(t){return (t||"").toLocaleLowerCase("ru").replace(/ё/g,"е").replace(/[^a-z0-9а-я]/gi,"")}
const service=db.fields.indexOf("Сервер проверки услуг");
function hosts(n){
 return [n.native,...n.choices.map(c=>c.key)].map(k=>file(k)?.values?.[service]).filter(v=>v?.includes("."))
}
function found(n){const data=[n.name,n.country,n.aliases,n.apn,n.native,n.goal,...hosts(n),...n.choices.map(c=>c.key+" "+c.title),...db.brief[n.id]].map(query).join(" ");
 return (mode==="Все"||mode===n.country)&&$("q").value.split(/\s+/).every(t=>data.includes(query(t)))}
function ref(key){let src=db.sources[key],x=tag("a",null,src.label);x.href=src.url;x.target="_blank";x.rel="noopener noreferrer";return x}
function file(key){
 const set=db.s[$("build").selectedIndex].files;
 if(!key)return null;
 if(key.includes("@"))return set.find(f=>f.name+"@"+f.version===key);
 return set.find(f=>f.name===key&&!f.bundled)||set.find(f=>f.name===key)
}
function caption(f){return f.name+" "+f.version}
function count(a,b){return a&&b?a.values.reduce((n,x,i)=>n+(x!==b.values[i]?1:0),0):null}
function details(op,d){
 d.replaceChildren();
 const current=op.choices[choice[op.id]||0];
 const a=file(op.native),b=file(current.key);
 const warning=op.alert;
 const top=tag("div","intro",op.base);d.append(top);
 if(warning)d.append(tag("div","tips red",warning));
 const tabs=tag("div","terms");
 op.choices.forEach((c,j)=>{
  let label=c.key?c.key.replace("@"," "):c.title;
  const pick=button("opt",label,()=>{
   choice[op.id]=j;details(op,d);d.querySelectorAll(".opt")[j].focus({preventScroll:true})
  });
  pick.title=c.title;press(pick,c===current);tabs.append(pick)
 });
 d.append(tabs);
 const box=tag("div","pair"),pro=tag("div","tips"),con=tag("div","tips warn");
 pro.append(tag("b",null,current.title),document.createTextNode(current.benefit));
 con.append(tag("b",null,"Что учесть"),document.createTextNode(current.risk));box.append(pro,con);d.append(box);
 for(const [label,body] of [["По отзывам",op.report],["Проверка на SIM",op.check]]){
  const line=tag("p","note");line.append(tag("strong",null,label+" · "),document.createTextNode(body));d.append(line)
 }
 const sources=tag("div","src");for(const id of op.refs)sources.append(ref(id));d.append(sources);
 if(!b&&current.key){d.append(tag("p","tips warn note","В этой сборке нет "+current.key.replace("@"," ")+". Варианты других версий автоматически не подставляются."));return}
 if(!a&&!b){d.append(tag("p","note","Проверьте имя и версию на своей SIM. В примерах нет отдельного пакета под названием этого оператора."));return}
 const bar=tag("div","diffbar"),tbl=tag("table"),both=!!(a&&b);
 const title=tag("h3",null,both?"Различий в файлах — "+count(a,b)+" из "+db.fields.length:"Настройки файла · "+caption(a||b));
 bar.append(title);
 if(both){
  const check=tag("input");check.type="checkbox";check.checked=only;
  const l=tag("label");l.append(check,document.createTextNode(" Только отличия"));bar.append(l);
  check.onchange=()=>{only=check.checked;populate()}
 }
 d.append(bar);
 const firmware=tag("p","note",db.s[$("build").selectedIndex].title+" · Значения прочитаны из файлов этой сборки. Сравнение не подтверждает доступность услуги у оператора.");d.append(firmware);
 d.append(firmware);
 if(service>=0&&[a,b].some(f=>f?.values?.[service]?.includes("."))){
  d.append(tag("p","note","Адрес сервера проверки услуг указан в файле. Из этого нельзя заключить, что устройство подключалось к нему или передало данные."))
 }
 function populate(){
  tbl.replaceChildren();
  const head=tag("thead"),tr=tag("tr");
  for(const name of ["Параметр",...[a,b].filter(Boolean).map(caption)])tr.append(tag("th",null,name));
  head.append(tr);tbl.append(head);const tbody=tag("tbody");
  for(const i of db.order){
   let different=both&&a.values[i]!==b.values[i];
   if(both&&only&&!different)continue;
   const row=tag("tr",different?"ch":"");
   row.append(tag("td",null,db.fields[i]));
   for(const f of [a,b].filter(Boolean))row.append(tag("td",null,f.values[i]));
   tbody.append(row)
  }
  tbl.append(tbody)
 }
 populate();d.append(tbl)
}
function render(){
 comparison.replaceChildren();
 let hits=0;
 db.ops.filter(found).forEach(op=>{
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
  native.append(textcell("compactlabel","Штатный пакет"),document.createTextNode(base?caption(base):op.native||"Уточнить на SIM"),tag("small",null,op.apn));
  start.append(textcell("compactlabel","С чего начать"),textcell(rec?"pill":"pill stay",!rec?"Оставить свой":alt?caption(alt):"Нет в сборке"));
  if(qty!==null)start.append(textcell("second","Различий  "+qty+" из "+db.fields.length));
  const benefit=textcell("benefit"),risk=textcell("risk");
  benefit.append(textcell("compactlabel","Зачем"),document.createTextNode(why));
  risk.append(textcell("compactlabel","Что учесть"),document.createTextNode(caution));
  s.append(brand,native,start,benefit,risk,textcell("caret"));
  const d=tag("div","detail");d.id="network-"+op.id;d.hidden=op.id!==selected;
  if(!d.hidden)details(op,d);
  el.append(s,d);comparison.append(el);hits++
 });
 $("nothing").hidden=hits!==0;
 $("count").textContent=hits+" из "+db.ops.length;
}
for(const [i,s] of db.s.entries()){
 const option=tag("option",null,s.title);option.value=i;option.selected=s.target.build==="24C69"&&s.target.product==="iPhone18,1";$("build").append(option)
}
for(const b of document.querySelectorAll(".flagset button"))b.onclick=()=>{
 mode=b.textContent;for(const x of b.parentElement.children)press(x,b===x);selected="";render()
};
$("build").onchange=render;
$("q").oninput=()=>{selected="";render()};
$("reset").onclick=()=>{$("q").value="";document.querySelector(".flagset button").click();$("q").focus()};
render();
