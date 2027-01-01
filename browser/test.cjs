"use strict";
const fs=require("node:fs");
const path=require("node:path");
const assert=require("node:assert/strict");
const makeIndex=require("./guide-index.js");
const source=fs.readFileSync(process.argv[2],"utf8");
const inventory=JSON.parse(source.startsWith("{")?source:
    source.split('<script type="application/json" id="book">')[1].split('</script>')[0]);
const lib=makeIndex(inventory);
const proof=JSON.parse(fs.readFileSync(path.join(__dirname,"../check/Cases/WindowsPairs.json"),"utf8"));
let pageCount=0,rowCount=0;
for(const d of lib.devices){
    assert.equal(lib.order(d.tablet).length,31);
    assert.equal(new Set(lib.order(d.tablet)).size,31);
    assert.ok(d.ru&&d.en&&d.product&&d.board&&d.releases.length);
    for(const release of d.releases){
        assert.equal(lib.page(d.product,release.build),release);
        if(!release.contents)continue;
        pageCount++;
        const names=new Set();
        for(const row of release.contents){
            const entry=lib.info(row);
            assert.ok(entry[0]&&entry[1]&&entry[3]&&entry[4]);
            assert.ok(!names.has(entry[0]));
            names.add(entry[0]);
            assert.equal(lib.vector(row).length,31);
            rowCount++;
        }
    }
}
for(const v of inventory.vectors)for(const i of v)assert.ok(inventory.notes[i]);
for(const cell of inventory.notes)assert.ok(cell.length===8&&cell.every(item=>typeof item==="string"&&item.length));
assert.equal(rowCount,inventory.total);
assert.equal(pageCount,inventory.catalogs);
assert.equal(lib.editions("",true).length,pageCount);
assert.equal(lib.editions("",false).length,lib.devices.reduce((s,d)=>s+d.releases.length,0));
for(const f of inventory.fields){
    assert.ok(f.ru&&f.en);
    for(const id of f.terms)assert.ok(lib.terms("",[id]).length>0,id);
}
for(const term of inventory.glossary)assert.equal(lib.terms(term[0])[0][0],term[0]);
let matched=0;
for(const pair of proof){
    const c=lib.page(pair.Product,pair.Build);
    const a=lib.find(c,pair.A),b=lib.find(c,pair.B);
    assert.deepEqual(lib.differences(a,b),pair.Fields);
    assert.deepEqual(lib.differences(b,a),pair.Fields);
    assert.equal(lib.differences(b,b).length,0);
    matched+=1;
}
const matches=lib.editions("A3523 24D5036h",true);
assert.equal(matches.length,1);
const {device,release}=matches[0];
assert.equal(device.product,"iPhone18,1");
assert.equal(release.contents.length,680);
assert.equal(lib.search(release,"=mtn_cy @CY").length,1);
assert.equal(lib.info(lib.search(release,"=MTN_cy")[0])[1],"74.5.1");
assert.equal(lib.search(release,"=MTN_cy @RU").length,0);
assert.equal(lib.variants(device,"MTN_cy").find(x=>x.release.build==="24D5036h").release,release);
assert.equal(lib.editions("A3523 24D5036h",false)[0].release,release);
const other=lib.page(device.product,"24B156");
assert.equal(other.contents.length,679);
assert.equal(lib.search(other,"=MTN_cy").length,1);
assert.equal(lib.search(other,"=Tele2_ru").length,1);
assert.equal(lib.differences(lib.find(other,"Tele2_ru"),lib.find(other,"MobiCom_mn")).length,14);
assert.ok(lib.search(other,"Кипр").length>0);
assert.ok(lib.search(other,"Cyprus").length>0);
assert.equal(lib.search(other,"=MTN_cy!").length,0);
assert.equal(lib.search(other,"<script>").length,0);
assert.equal(lib.search(undefined,"").length,0);
assert.equal(lib.editions("fake_device_100000001",false).length,0);
console.log("OK",pageCount,"catalogs",rowCount,"profiles",rowCount*inventory.fields.length,
    "fields",matched,"Windows pairs",inventory.glossary.length,"terms");
