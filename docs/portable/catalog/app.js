"use strict";
const [models, builds, variants] = @DATA@;
const by = id => document.getElementById(id);
const choice = by("model"), version = by("version"), search = by("find");
const text = (id, value) => { by(id).textContent = value; };
const format = number => number.toLocaleString("ru-RU");
const osName = () => tablet ? "iPadOS" : "iOS";
const label = row => osName() + " " + row[0] + " (" + row[2] + ")" + (row[5] ? " · OTA" : "");
const normalize = value => value.trim().toLowerCase().replace(/ё/g,"е").replace(/бета[- ]?/g,"beta ").replace(/\s+/g," ").replace(/(\d),(?=\d)/g,"$1.");
const previous = ["iPhone18,1", "iPad7,12"];
const picked = new Map();
let model, rows, stable, tablet = false;
function badge(message,state) {
  text("state",message);
  by("state").dataset.state = state;
}
function paint(){
  const index = version.selectedIndex;
  by("copies").hidden = true;
  if (index < 0 || version.disabled){
    badge("Нужная сборка не найдена","miss");
    text("choice",model[2]);
    text("date","");
    text("coverage","Сверьте модель, написание версии и код сборки. Новые выпуски могут появиться в программе позже даты этой справки.");
    return;
  }
  const id = Number(version.value);
  const b = builds[id];
  const [,count,partial] = rows.find(([key]) => key === id);
  // Filtering can temporarily hide the user’s selection. Only a change event commits it.
  const variants = rows.filter(([k]) => builds[k][0] === b[0]);
  if (variants.length > 1) {
    const ids = variants.map(([k]) => builds[k][2]).reverse();
    text("copies", "У " + osName() + " " + b[0] + " несколько сборок (" + ids.join(", ") + "). Сверьте код на устройстве.");
    by("copies").hidden = false;
  }
  text("choice",label(b));
  const when = b[4] ? b[4].split("-").reverse().join(".") : "";
  const channel = {stable:"Стабильный выпуск",beta:"Бета-версия",rc:"Кандидат в релиз"}[b[3]];
  text("date",[channel,when].filter(Boolean).join(" · "));
  if (partial) {
    badge("Данные есть для части пакетов","fetch");
    text("coverage","Встроено " + format(count) + " из 305 контрольных записей. MySIM исключён из этой выборки, поскольку подтвердить подпись не удалось. Остальные пакеты проверяются отдельно.");
  } else if (count > 0) {
    badge("Есть контрольные данные","ok");
    text("coverage","Контрольных записей в каталоге этой сборки — " + format(count) + ". Для скачивания самих пакетов нужен интернет.");
  } else {
    badge("Есть в списке выпусков","fetch");
    text("coverage","Откройте «Загрузки» и запросите каталог у Apple. Для этой сборки нет встроенного набора контрольных данных. Возможность проверки зависит от источника.");
  }
}
function filter(){
  const parts = normalize(search.value).match(/(?:beta|rc)\s+\d+|\S+/g) || [];
  by("reset").hidden = !search.value;
  const was = picked.get(model[0]);
  const visible = rows.filter(([id]) => {
    const haystack = normalize(label(builds[id]));
    return parts.every(part => /^(beta|rc) [0-9]+$/.test(part)
      ? (" " + haystack + " ").includes(" " + part + " ")
      : haystack.includes(part));
  });
  version.replaceChildren();
  for(const [id] of visible)version.add(new Option(label(builds[id]),String(id)));
  version.disabled = !visible.length;
  if (!visible.length)version.add(new Option("Нет совпадений",""));
  else if (visible.some(([id]) => id === was))version.value = String(was);
  else if (!parts.length)version.value = String(stable[0][0]);
  text("found",format(visible.length)+" из "+format(rows.length));
  paint();
}
function pickModel(){
  model = models.find(row => row[0] === choice.value);
  previous[Number(tablet)] = model[0];
  rows = model[4];
  stable = rows.filter(([id]) => builds[id][3] === "stable");
  for (const [prefix,point] of [["first",stable[stable.length-1]],["last",stable[0]]]){
    const release = builds[point[0]][1];
    const ids = stable.filter(([k]) => builds[k][1] === release).map(([k]) => builds[k][2]);
    text(prefix === "first" ? "first" : "latest",osName() + " " + release);
    text(prefix + "Id","(" + ids.reverse().join(", ") + ")");
  }
  text("product",model[2] + " · " + model[0] + " · " + model[1]);
  text("tag",model[3] ? "Модем 5G" : "Только LTE");
  text("models",tablet ? "Wi-Fi + Cellular" : "Сотовая связь");
  text("radio",!model[3] ? "У этой модели нет модема 5G. Выбирайте параметры мобильных данных, APN и раздачи интернета." :
    "Модем поддерживает 5G. Диапазон зависит от варианта устройства. МТС в России указывает n1 и n79. Поддержка n78 и пункт 5G в меню не подтверждают подключение к сети.");
  text("summary",tablet ?
    "Для iPad Wi-Fi + Cellular с iPadOS 18 и новее доступны профили мобильных данных. Для записи нужны одна распознанная линия и подходящий исходный пакет возврата. Сброс привязки на iPad недоступен. Голосовые услуги iPhone на планшет не переносятся." :
    "В каталоге есть серия iPhone 12, включая mini, iPhone SE 3 и более новые модели с iOS 18 или новее. Если важны звонки по Wi-Fi в роуминге, сравните настройки до смены профиля.");
  by("apple").href = "https://support.apple.com/ru-ru/" + (tablet ? "108787" : "108383");
  text("os","Версия " + osName());
  search.placeholder="Например, " + label(builds[stable[0][0]]);
  search.value = "";
  filter();
}
function show(isPad){
  if (tablet === isPad && model) return;
  tablet = isPad;
  by("phone").setAttribute("aria-pressed",String(!tablet));
  by("pad").setAttribute("aria-pressed",String(tablet));
  text("modelLabel",tablet ? "Модель iPad с модемом" : "Модель iPhone");
  choice.replaceChildren();
  for (const [product,,name] of models){
    if (product.startsWith(tablet ? "iPad" : "iPhone")) choice.add(new Option(name,product));
  }
  choice.value = previous[Number(isPad)];
  pickModel();
}
const finder=by("identify"), code=by("number"), list=by("choices");
let lookupGeneration = 0;
function chooseNumber(){
  const stamp=++lookupGeneration;
  list.replaceChildren();
  const raw=code.value.trim().toUpperCase().replace(/^А/,"A").replace(/^A\s+/,"A");
  const valid=/^A?\d{4}$/.test(raw);
  const rec=valid && variants.find(([n])=>n===("A"+raw.slice(-4)));
  const source=by("datasheet");
  source.hidden=true;
  if (!rec){
    text("interpretation",!raw ? "Номер начинается с A. Он есть в разделе «Об этом устройстве»." :
        (valid ? "Номера нет в этой справке. Проверьте модель на устройстве. Текущий выбор сохранён." :
        "Нужны буква A и четыре цифры. Не вводите серийный номер."));
    return;
  }
  const [number,pids,name,market,bands,url]=rec;
  source.href=url; source.hidden=false;
  const title=name+" · "+number+" · "+market;
  if(!pids.length){
    text("interpretation",title+". Сотового модема нет. Эта модель не подходит для профилей. Выбор ниже сохранён.");
    return;
  }
  const network=bands.length ? "Заявлены " + bands.map(n=>"n"+n).join(", ")+". " : "";
  text("interpretation",title+". "+network+(pids.length>1 ? "Выберите объём памяти." : "Подтвердите модель."));
  for (const id of pids){
    const row=models.find(m=>m[0]===id);
    const button=document.createElement("button");
    button.type="button"; button.textContent=row[2];
    button.addEventListener("click",()=>{
      if(stamp!==lookupGeneration)return;
      const isPad=id.startsWith("iPad");
      previous[Number(isPad)]=id;
      if(tablet!==isPad)show(isPad);
      else if(choice.value!==id){choice.value=id;pickModel();}
      finder.open=false;
      choice.focus();
    });
    list.append(button);
  }
}
code.addEventListener("input",chooseNumber);
chooseNumber();
function assess(){
  const value = by("wbuild").value.trim();
  const match = /^(?:10\.0\.)?(\d{5})(?:\.\d{1,7})?$/.exec(value);
  const n = match ? Number(match[1]) : 0;
  let info;
  if(!value)info = "Для Windows 10 ориентиры — 22H2 (19045) и Enterprise LTSC 2021 (19044). Оформление Windows 11 включается с 21H2 (22000).";
  else if(n < 10000 || n > 39999)info = "Введите номер сборки целиком, например 19045. Версия 22H2 указывается в другом поле.";
  else if(n === 19044)info = "Windows 10 21H2 (19044). Проверьте, указана ли в редакции Enterprise LTSC 2021.";
  else if(n === 19045)info = "Windows 10 22H2 (19045). Приложение использует режим Windows 10.";
  else if(n < 22000)info = "Сборка ниже порога оформления Windows 11. Для Windows 10 проверяли только режимы 19044 и 19045.";
  else info = "Приложение использует оформление Windows 11. Проверьте, что процессор и система — x64.";
  text("winInfo",info);
}
by("phone").addEventListener("click",()=>show(false));
by("pad").addEventListener("click",()=>show(true));
by("reset").addEventListener("click",()=>{ search.value = "";filter();search.focus(); });
choice.addEventListener("change",pickModel);
search.addEventListener("input",filter);
version.addEventListener("change",()=>{
  if (!version.disabled && version.selectedIndex>=0) picked.set(model[0],Number(version.value));
  paint();
});
by("wbuild").addEventListener("input",assess);
show(false);
assess();
