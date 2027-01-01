"use strict";
// This module has no browser dependency. The renderer consumes read-only rows.
// Compare raw value identities, indirect policies and MMS metadata exactly as on Windows.
function makeIndex(data) {
    const normalize = value => String(value ?? "").toLowerCase().replace(/ё/g,"е").replace(/[^\p{L}\p{N}]+/gu,"");
    const tokens = value => value.trim().split(/\s+/).filter(Boolean);
    const words = value => tokens(value).map(normalize).filter(Boolean);
    const devices = data.devices;
    const searchKeys = data.items.map(item => normalize(item.join(" ")));
    const shape = /^[A-Za-z0-9._-]+$/;
    function page(product,build) {
        return devices.find(device=>device.product===product)?.releases.find(release=>release.build===build);
    }
    function info(id) { return data.items[data.rows[id][0]]; }
    function vector(id) { return data.vectors[data.rows[id][1]]; }
    function note(id,n) { return data.notes[vector(id)[n]]; }
    function find(release,name) { return release?.contents?.find(id=>info(id)[0]===name); }
    function variants(device,name) {
        return device.releases.flatMap(release=>{
            const id=find(release,name);
            return id===undefined?[]:[{release,id}];
        });
    }
    function search(release,text) {
        if (!release?.contents) return [];
        const rules=tokens(text).map(term=>{
            if(term.startsWith("=")){
                const key=term.slice(1).toLowerCase();
                return id=>shape.test(key)&&key===info(id)[0].toLowerCase();
            }
            if(term.startsWith("@")){
                const key=term.slice(1).toUpperCase();
                return id=>/^[A-Z]{2}$/.test(key)&&key===info(id)[2].toUpperCase();
            }
            const word=normalize(term);
            return id=>word!==""&&searchKeys[data.rows[id][0]].includes(word);
        });
        return release.contents.filter(id=>rules.every(rule=>rule(id)));
    }
    function editions(query,onlyWithProfiles,preferred) {
        const wanted=words(query);
        const result=[];
        for(const device of devices) {
            const description=normalize([device.ru,device.en,device.product,device.board,...device.numbers].join(" "));
            const remaining=wanted.filter(q=>!description.includes(q));
            for(const release of device.releases){
                if(onlyWithProfiles&&!release.contents)continue;
                if(remaining.length){
                    const title=normalize(release.title+" "+release.date);
                    if(!remaining.every(q=>title.includes(q)))continue;
                }
                result.push({device,release});
            }
        }
        // Stable ordering inside the preferred model and in all other groups.
        result.sort((a,b)=>Number(b.device===preferred)-Number(a.device===preferred));
        return result;
    }
    const indirect=new Set(["Companion","Conditional","Region","System"]);
    const abbreviated=a=>indirect.has(a[0])?a[3]+" · "+a[1]:a[1];
    const centerChange=(a,b)=>a[7]!=="0"&&b[7]!=="0"&&a[7]!==b[7];
    function changed(a,b,i){
        if(a[5]!==b[5])return true;
        if(i!==26&&a[6]!=="1"&&b[6]!=="1")return false;
        return (i===26&&centerChange(a,b))||
            ((indirect.has(a[0])||indirect.has(b[0]))&&abbreviated(a)!==abbreviated(b));
    }
    function differences(id,other){
        const left=vector(id),right=vector(other);
        return data.fields.flatMap((f,i)=>changed(data.notes[left[i]],data.notes[right[i]],i)?[i]:[]);
    }
    const tabletFirst=[30,7,8,9,10,20,22,14,15];
    function order(tablet){
        const indexes=data.fields.map((f,i)=>i);
        return tablet?[...tabletFirst,...indexes.filter(i=>!tabletFirst.includes(i))]:indexes;
    }
    function terms(q,ids) {
        const keys=words(q);
        return data.glossary.filter(term=>{
            if(ids&&!ids.includes(term[0]))return false;
            const key=normalize(term.join(" "));
            return keys.every(s=>key.includes(s));
        }).sort((a,b)=>Number(normalize(b[0])===normalize(q))-Number(normalize(a[0])===normalize(q)));
    }
    return {devices,data,page,info,find,variants,vector,note,search,editions,differences,centerChange,order,terms};
}
if(typeof module!=="undefined"&&module.exports)module.exports=makeIndex;
