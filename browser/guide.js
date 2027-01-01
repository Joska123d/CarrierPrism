"use strict";
(()=>{
    const $=selector=>document.querySelector(selector);
    const el=(tag,cls="",value="")=>{
        const element=document.createElement(tag);
        if(cls)element.className=cls;
        if(value!=="")element.textContent=value;
        return element;
    };
    const btn=(title,fn,cls="")=>{
        const b=el("button",cls,title);
        b.type="button";b.onclick=fn;
        return b;
    };
    let lang="ru";
    const t=(ru,en)=>lang==="ru"?ru:en;
    const number=n=>n.toLocaleString(t("ru-RU","en-US"));
    const set=(sel,text)=>$(sel).textContent=text;
    const title=(sel,text)=>{$(sel).title=text;$(sel).setAttribute("aria-label",text);};
    const query=$("#query"),modal=$("#modal"),area=$("#modal-body"),controls=$("#modal-tools");
    const osTheme=window.matchMedia("(prefers-color-scheme: dark)");
    let manual=false;
    const lib=makeIndex(JSON.parse($("#book").textContent));
    $("#book").remove();
    const data=lib.data, fields=data.fields;
    const name=ob=>ob[lang];
    const start=lib.devices.find(m=>m.product==="iPhone18,1")||lib.devices[0];
    const withProfiles=m=>m.releases.filter(r=>r.contents);
    let device=start,release=lib.page(start.product,"24B156");
    if(!release?.contents)release=withProfiles(start)[0];
    let row=lib.find(release,"Tele2_ru")??release.contents[0];
    let base=null, matches=[],page=0;
    const size=12;
    const info=lib.info;
    const heading=id=>info(id)[0]+"  "+info(id)[1];
    const region=id=>info(id)[t(3,4)];
    const shortRelease=r=>r.title.replace("iPadOS ","").replace("iOS ","");
    function theme(dark) {
        document.documentElement.dataset.theme=dark?"dark":"light";
        set("#palette span",dark?t("Светлая","Light"):t("Тёмная","Dark"));
        title("#palette",dark?t("Включить светлую тему","Switch to light mode"):t("Включить тёмную тему","Switch to dark mode"));
    }
    function labels(){
        document.documentElement.lang=lang;
        set("#brand-note",t("Справочник в браузере","Browser guide")+" · "+data.edition);
        set("#help span",t("Словарь","Glossary"));
        set("#language span",t("EN","RU"));
        title("#language",t("English","Русский"));
        title("#about",t("О справочнике","About this guide"));
        title("#dismiss",t("Закрыть","Close"));
        set("#devices-label",t("Устройство","Device"));
        set("#releases-label",t("Версия и сборка","OS version and build"));
        set("#all span",t("Все выпуски","All releases"));
        title("#all",t("Найти другое устройство или выпуск","Find another device or OS release"));
        set("#list-title",t("Профили","Profiles"));
        title("#prev",t("Предыдущие профили","Previous profiles"));
        title("#next",t("Следующие профили","Next profiles"));
        set("#changes-label",t("Только отличия","Differences only"));
        set("#local",t("●  Без сети и подключения устройства","●  Offline · No device connection"));
        set("#numbers",number(lib.devices.length)+t(" вариантов устройств   ·   "," device variants   ·   ")+
            number(data.catalogs)+t(" каталог   ·   "," catalogs   ·   ")+number(data.total)+t(" профилей"," profiles"));
        query.placeholder=t("Оператор, регион, @RU","Carrier, region, @US");
        query.setAttribute("aria-label",t("Поиск профилей","Search profiles"));
        theme(document.documentElement.dataset.theme==="dark");
    }
    function renderSelect(){
        const model=$("#device"),build=$("#release");
        model.replaceChildren(...lib.devices.map(d=>new Option(name(d),d.product,false,d===device)));
        build.replaceChildren(...withProfiles(device).map(r=>new Option(r.title,r.build,false,r===release)));
        model.title=[device.product,device.board,...device.numbers].join(" · ");
        build.title=release.title+" · "+release.date;
    }
    function newEdition(model,edition){
        if(!edition?.contents)return;
        const preferred=info(row)[0];
        device=model;release=edition;base=null;
        row=lib.find(release,preferred)??release.contents[0];
        query.value="";
        $("#changes").checked=false;
        renderSelect();filter(false);renderDetail();
    }
    function filter(auto){
        matches=lib.search(release,query.value);
        if(auto&&matches.length&&!matches.includes(row)){row=matches[0];renderDetail();}
        const place=matches.indexOf(row);
        page=Math.max(0,Math.floor(place/size));renderList(true);
    }
    function renderList(reset){
        const list=$("#results"),p=page*size;
        const savedTop=list.scrollTop;
        list.replaceChildren();
        set("#found",number(matches.length)+" / "+number(release.contents.length));
        if(!matches.length){
            const empty=el("div","empty",t("Совпадений нет. Показан ранее выбранный профиль.","No matches. The previously selected profile is still open."));
            empty.append(btn(t("Очистить поиск","Clear search"),()=>{query.value="";filter(false);query.focus();}));
            list.append(empty);
        }
        for(const id of matches.slice(p,p+size)){
            const button=btn("",()=>{
                row=id;renderList(false);renderDetail();
                if(matchMedia("(max-width:760px)").matches)$("#profile").focus();
                else list.querySelector('[aria-current="true"]')?.focus({preventScroll:true});
            },"profileItem"+(id===row?" chosen":""));
            const head=el("span");head.append(el("b","",info(id)[0]),el("em","",info(id)[1]));
            button.append(head,el("small","",region(id)));
            if(id===row)button.setAttribute("aria-current","true");
            list.append(button);
        }
        $("#prev").disabled=p===0;
        $("#next").disabled=p+size>=matches.length;
        set("#range",matches.length?number(p+1)+" – "+number(Math.min(p+size,matches.length))+" / "+number(matches.length):"0");
        if(reset){
            const selected=list.querySelector('[aria-current="true"]');
            list.scrollTop=0;
            if(selected)list.scrollTop=Math.max(0,selected.getBoundingClientRect().top-list.getBoundingClientRect().top-list.clientHeight*.38);
        }else list.scrollTop=savedTop;
    }
    function toggleCompare(){
        if(base)base=null;
        else{
            base={row,release};
            if(!matches.includes(row)){query.value="";filter(false);}
            query.select();query.focus();
        }
        $("#changes").checked=false;
        renderDetail();
    }
    function renderDetail(){
        const hasBase=base!==null;
        const waiting=hasBase&&row===base.row&&release===base.release;
        const changed=hasBase?lib.differences(base.row,row):[];
        const compared=hasBase&&!waiting;
        set("#profile",heading(row));
        set("#region",region(row)+"  ·  "+device.product+"  ·  "+device.board);
        set("#history span",t("Версии","Versions"));
        $("#history").disabled=lib.variants(device,info(row)[0]).length<2;
        set("#compare span",hasBase?t("Завершить","Finish"):t("Сравнить","Compare"));
        $("#compare-row").hidden=!hasBase;
        $("#changes").disabled=waiting;
        set("#diff",waiting?t("Выбери второй профиль в списке","Choose a second profile in the list"):
            t("Различий  ","Differences  ")+changed.length+" / "+fields.length);
        set("#warning",device.tablet?t("На iPad сначала показаны настройки мобильных данных. Остальные поля не подтверждают работу звонков и SMS.",
            "Mobile data settings come first on iPad. Other fields do not confirm calling or SMS support."):"");
        const list=$("#rows");list.replaceChildren();
        const top=el("div","pair top"+(compared?" triple":""));
        top.setAttribute("role","row");
        top.append(el("div","",t("Параметр","Setting")));
        for(const entry of compared?[base,{row,release}]:[{row,release}]){
            const h=el("div","",compared?heading(entry.row):t("Значение и источник","Value and source"));
            if(compared)h.append(el("small","",shortRelease(entry.release)));
            top.append(h);
        }
        for(const header of top.children)header.setAttribute("role","columnheader");
        list.append(top);
        const limit=compared&&$("#changes").checked;
        const equal=limit&&!changed.length;
        $("#same").hidden=!equal;
        set("#same",equal?t("Все 31 поле совпадают. Сними флажок, чтобы увидеть значения.","All 31 fields match. Clear the checkbox to see their values."):"");
        const paper=["CarrierPrism Cross "+data.edition,name(device),release.title];
        if(compared&&base.release!==release)paper.splice(2,0,base.release.title);
        if(limit)paper.push(t("Только отличия","Differences only"));
        set("#paper-title",paper.join("   ·   "));
        for (const i of lib.order(device.tablet)){
            const diff=compared&&changed.includes(i);
            if(limit&&!diff)continue;
            const pair=el("div","pair"+(compared?" triple":"")+(diff?" changed":""));
            pair.setAttribute("role","row");
            const label=el("div"),field=fields[i];
            label.setAttribute("role","rowheader");
            if(field.terms.length) {
                const b=btn(name(field),()=>glossary(field),"term");
                b.title=t("Пояснение в словаре","Explain this setting");
                label.append(b);
            }else label.textContent=name(field);
            pair.append(label);
            const center=compared&&i===26&&lib.centerChange(lib.note(base.row,i),lib.note(row,i));
            for(const id of compared?[base.row,row]:[row]){
                const cell=lib.note(id,i);
                const content=el("div",cell[0]==="Omitted"?"absent":"",cell[t(1,2)]);
                const foot=cell[t(3,4)]+(center?t(" · разные настройки центра MMS"," · different MMS center settings"):"");
                content.setAttribute("role","cell");
                content.append(el("small","",foot));
                pair.append(content);
            }
            list.append(pair);
        }
        set("#hint",t("Пунктирная линия открывает словарь. Значение в профиле не гарантирует работу услуги. Она также зависит от сети, SIM, тарифа и устройства.",
            "Choose a dotted label to see its glossary entry. A profile setting cannot guarantee service. Networks, plans, SIMs and devices also matter."));
    }
    function open(title,search,render) {
        set("#topic",title);
        controls.replaceChildren();area.replaceChildren();area.scrollTop=0;
        if(!modal.open)modal.showModal();
        document.body.classList.add("dialog-open");
        if(search){
            const label=el("label","find"),field=el("input");
            field.type="search";field.maxLength=80;field.placeholder=search;
            field.autocomplete="off";field.spellcheck=false;field.setAttribute("aria-label",search);
            field.oninput=()=>{area.replaceChildren();area.scrollTop=0;render(field.value);};
            label.append($(".listTop .find svg").cloneNode(true),field);controls.append(label);field.focus();
        }
        render("");
    }
    function glossary(field){
        open(field?name(field):t("Словарь · 44 термина","Glossary · 44 terms"),field?null:t("Например, IMS или USSD","Try IMS or USSD"),q=>{
            const terms=lib.terms(q,field?.terms);
            if(field)controls.append(btn(t("Весь словарь","All terms"),()=>glossary()));
            if(!terms.length)area.append(el("p","empty",t("Термин не найден","No matching term")));
            for(const word of terms){
                const entry=el("div","lex");
                entry.append(el("b","",word[0]+"  ·  "+word[t(1,2)]),el("p","",word[t(3,4)]),el("small","",word[5]));
                area.append(entry);
            }
        });
    }
    function allReleases(){
        let filtered=true,limit=60;
        const phrase=t("Модель, A3523, версия или номер сборки","Model, A3523, version or build number");
        function render(q){
            const all=lib.editions(q,filtered,device);area.replaceChildren();
            area.append(el("p","muted",t("Найдено  ","Matches  ")+number(all.length)+
                t("  ·  Сначала выбранная модель","  ·  Current device first")));
            if(!all.length)area.append(el("p","empty",filtered?t("Попробуй снять флажок и посмотреть выпуски без каталога.",
                "Clear the checkbox to include releases without a saved catalog."):t("Такого выпуска нет в справочнике.","Release not found in this edition.")));
            for(const {device:model,release:r} of all.slice(0,limit)){
                const active=model===device&&r===release;
                const line=btn("",()=>{modal.close();newEdition(model,r);},"option"+(active?" chosen":""));
                line.append(el("span","",name(model)+" · "+r.title),el("small","",
                    [r.date,model.product,model.board,r.contents?
                    (t("Профилей  ","Profiles  ")+number(r.contents.length)):t("Список профилей не сохранён","No saved profiles")].filter(Boolean).join("  ·  ")));
                line.disabled=!r.contents;
                area.append(line);
            }
            if(all.length>limit){
                const next=btn(t("Показать ещё","Show more"),()=>{
                    const position=area.scrollTop;limit+=60;render(q);area.scrollTop=position;
                    area.querySelectorAll(".option")[limit-60]?.focus({preventScroll:true});
                });
                area.append(next);
            }
        }
        open(t("Выпуски iOS и iPadOS","iOS and iPadOS releases"),phrase,q=>{limit=60;render(q);});
        const label=el("label","check"),check=el("input");
        check.type="checkbox";check.checked=filtered;
        check.onchange=()=>{filtered=check.checked;limit=60;area.scrollTop=0;render(controls.querySelector('input').value);};
        label.append(check,el("span","",t("Только с профилями","With profiles only")));controls.append(label);
    }
    function versions(){
        const current=info(row)[0],currentRow=row;
        open(t("Сравнить версии · ","Compare builds · ")+current,null,()=>{
            area.append(el("p","note",t("Сейчас открыта ","Selected build · ")+release.title+" · "+heading(row)));
            for(const {release:r,id} of lib.variants(device,current)){
                const level=lib.differences(id,currentRow).length;
                const choice=btn("",()=>{
                    modal.close();
                    base={row:id,release:r};
                    $("#changes").checked=level>0;
                    renderDetail();
                    $("#profile").focus();
                },"option"+(r===release?" chosen":""));
                choice.append(el("span","",r.title+"  ·  "+info(id)[1]),
                    el("small","",r===release?t("Выбрано","Selected"):t("Различий  ","Differences  ")+level+" / "+fields.length));
                choice.disabled=r===release;
                area.append(choice);
            }
        });
    }
    function about(){
        const info=[
            [t("Что входит в файл","What is included"),
             t("Это автономная копия каталогов CarrierPrism Cross. Она показывает только пакеты выбранной прошивки. Для 751 сочетания модели, платы и сборки сохранены профили. Для остальных выпусков доступна информация о версии.",
               "This offline copy of CarrierPrism Cross shows only the profiles from the chosen firmware. It contains 751 model, board and build catalogs. Other releases have version information only.")],
            [t("Как сравнивать","How to compare"),
             t("В поиске введи =MTN_cy для точного имени или @CY для страны. Выбери первый профиль, нажми «Сравнить» и выбери второй. Кнопка «Версии» сравнит один профиль для двух сборок. Пунктирные подписи открывают словарь.",
               "Type =MTN_cy for an exact name or @CY for a country. Select a profile, click Compare, then choose a second profile. Versions compares the same profile across OS builds. Dotted labels open the glossary.")],
            [t("Почему показаны разные объяснения","Understanding differences"),
             t("Разные причины отсутствия одного и того же поля сами по себе не считаются отличием. Учитываются разные значения, подтверждённые правила системы и параметры центра MMS. Выключенная опция и отсутствие записи имеют разный смысл.",
               "Two explanations for an absent setting do not in themselves indicate a difference. The comparison accounts for different values, applicable system policies and MMS center settings. A missing setting is different from an explicit off value.")],
            [t("Как сохранить результат","Keeping a copy"),
             t("Используй печать в браузере для сохранения таблицы в PDF. Данные и выбор остаются на этом устройстве. Страница не обращается в сеть, не открывает журналы или CPRX и не меняет настройки SIM. В новой версии справочника открой новый файл.",
               "Use the browser print command to save the table as PDF. Your selection stays on this device. The page makes no network requests, reads no logs or CPRX and cannot change SIM settings. To update the guide, open a newer file.")],
            [t("Источник и ограничения","Source and limits"),
             t("CarrierPrism Cross 8.14.1 · Joska123d. Исходный проект CarrierSelector разработал yvl86. Сведения из каталогов не гарантируют доступность услуг в конкретной сети.",
               "CarrierPrism Cross 8.14.1 · Joska123d. Original CarrierSelector by yvl86. Catalog entries cannot guarantee service on a particular network.")]
        ];
        open(t("Об этом справочнике","About this guide"),null,()=>{
            for(const [question,answer] of info)area.append(el("h3","",question),el("p","",answer));
        });
    }
    modal.onclose=()=>document.body.classList.remove("dialog-open");
    $("#dismiss").onclick=()=>modal.close();
    $("#language").onclick=()=>{lang=t("en","ru");labels();renderSelect();renderList(false);renderDetail();};
    $("#palette").onclick=()=>{manual=true;theme(document.documentElement.dataset.theme!=="dark");};
    osTheme.addEventListener?.("change",e=>{if(!manual)theme(e.matches);});
    $("#about").onclick=about;
    $("#help").onclick=()=>glossary();
    $("#device").onchange=event=>{
        const target=lib.devices.find(m=>m.product===event.target.value);
        const candidates=withProfiles(target);
        newEdition(target,candidates.find(r=>r.build===release.build)||candidates[0]);
    };
    $("#release").onchange=event=>newEdition(device,lib.page(device.product,event.target.value));
    $("#compare").onclick=toggleCompare;
    $("#changes").onchange=renderDetail;
    $("#history").onclick=versions;
    $("#all").onclick=allReleases;
    $("#prev").onclick=()=>{if(page>0){page--;renderList(true);}};
    $("#next").onclick=()=>{if((page+1)*size<matches.length){page++;renderList(true);}};
    query.oninput=()=>filter(true);
    query.onkeydown=event=>{
        if((event.key==="ArrowDown"||event.key==="Enter")&&matches.length){
            event.preventDefault();
            $("#results .profileItem")?.focus();
        }
    };
    document.addEventListener("keydown",event=>{
        if(modal.open||event.ctrlKey||event.metaKey||event.altKey||event.target?.matches("input,select"))return;
        if(event.key==="/"){event.preventDefault();query.focus();query.select();}
        if(event.key==="Escape"&&base)toggleCompare();
    });
    theme(osTheme.matches);labels();renderSelect();
    $("#loading").hidden=true;$("#view").hidden=false;
    filter(false);renderDetail();
})();
