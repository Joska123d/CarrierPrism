// Optional Node check for a local compatibility page produced by build.py.
// A tiny select/input implementation exercises the script without a browser.
"use strict";
const assert = require("node:assert/strict");
const vm = require("node:vm");
const data = require("node:fs").readFileSync(process.argv[2], "utf8");
const fields = new Map();
class Field {
  constructor(text="", value="") {
    this.textContent=text; this.value=value; this.hidden=false; this.disabled=false;
    this.children=[]; this.dataset={}; this.events=new Map(); this.type="";
  }
  set selectedIndex(n){ this.value=this.children[n]?.value??""; }
  get selectedIndex(){ return this.children.findIndex(c=>c.value===this.value); }
  setAttribute(n,v){ this[n]=v; }
  add(c){ if(!this.children.length)this.value=c.value; this.children.push(c); }
  append(...c){ this.children.push(...c); }
  appendChild(c){ this.append(c); }
  replaceChildren(...c){ this.children=[...c]; this.value=""; }
  addEventListener(ev,cb){ this.events.set(ev,cb); }
  fire(ev){ this.events.get(ev)(); }
  set(v,ev="input"){ this.value=String(v); this.fire(ev); }
  focus(){}
}
for(const [,id] of data.matchAll(/ id="([a-zA-Z0-9_-]+)"/g)){
  assert(!fields.has(id)); fields.set(id,new Field());
}
const field = id=>{ assert(fields.has(id),id); return fields.get(id); };
const ctx=vm.createContext({document:{getElementById:field,createElement:()=>new Field()},Option:Field});
const script=data.match(/<script>([\s\S]+?)<\/script>/)[1];
vm.runInContext(script,ctx,{timeout:4000});
const find=field("find"), release=field("version"), current=field("choice"), phone=field("model");
const item = build=>release.children.find(c=>c.textContent.includes("("+build+")"));
const select = build=>release.set(item(build).value,"change");
assert.equal(phone.value,"iPhone18,1");
assert(current.textContent.includes("24C101"));
select("24D5036h");
find.set("24D5036l");
assert(current.textContent.includes("24D5036l"));
find.set("несуществующая");
assert(release.disabled && !field("date").textContent);
field("reset").fire("click");
assert(current.textContent.includes("24D5036h"),"clear a temporary search without losing explicit selection");
find.set("27,4 бета-1"); assert.equal(release.children.length,2);
select("24D5036l");
field("reset").fire("click");
assert(current.textContent.includes("24D5036l"));
const lookup=field("number"), list=field("choices");
for (const miss of ["A","X3523","A9999","А35234","356789123456789","", "AX XX"]){
  lookup.set(miss);
  assert(!list.children.length && phone.value==="iPhone18,1");
}
const slot=(i=0)=>list.children[i].fire('click');
lookup.set("а 3717");
assert.equal(list.children.length,1);
const superseded=list.children[0];
lookup.set("A3360"); assert(!list.children.length && field("interpretation").textContent.includes("Wi-Fi"));
superseded.fire('click'); assert.equal(phone.value,"iPhone18,1");
lookup.set("A2379"); assert.equal(list.children.length,2); slot(1);
assert.equal(phone.value,"iPad13,11");
lookup.set("a3473");slot();assert.equal(phone.value,"iPhone19,3");
lookup.set("а3717");slot();assert.equal(phone.value,"iPhone19,7");
field("pad").fire("click"); assert.equal(phone.value,"iPad13,11");
phone.set("iPad13,2","change"); select("22C5125e");
assert(field("coverage").textContent.includes("304 из 305"));
const rows=vm.runInContext("variants",ctx);
let wifi=0, both=0, sent=0;
for(const [no,pids] of rows){
  lookup.set(no);
  assert.equal(list.children.length,pids.length);
  if(!pids.length)wifi++;
  if(pids.length===2)both++;
  for(const [i,pid] of pids.entries()){
    lookup.set(no); slot(i);
    assert.equal(phone.value,pid);
    const tablet=pid.startsWith("iPad");
    assert.equal(field("models").textContent,tablet ? "Wi-Fi + Cellular" : "Сотовая связь");
    assert.equal(field("summary").textContent.includes("Сброс привязки на iPad недоступен"),tablet);
    assert(!release.disabled && current.textContent.includes(pid.startsWith("iPad")?"iPadOS":"iOS"));
    assert(find.placeholder.includes(pid.startsWith("iPad")?"iPadOS":"iOS"));
    sent++;
  }
}
assert.deepEqual([rows.length,wifi,both,sent],[232,30,12,214]);
console.log("PASS selected build retained, both beta revisions, partial, Wi-Fi-only, stale click,",
    rows.length,"A-numbers,",wifi,"Wi-Fi,",both,"storage choices,",sent,"selections");
