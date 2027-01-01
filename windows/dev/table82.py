from pathlib import Path
from html import escape
import base64
import hashlib
import json
import re
import sys

root = Path(__file__).resolve().parents[1]


def asset(name):
    return json.loads((root / "app/Assets" / name).read_bytes())


def b64(data):
    return base64.b64encode(data).decode("ascii")


def integrity(text):
    return "'sha256-" + b64(hashlib.sha256(text.encode()).digest()) + "'"


def resolved(files, key):
    """Only an explicit version may refer to a separately bundled copy."""
    kit = key.endswith("@kit")
    if kit:
        key = key[:-4]
    name, separator, version = key.partition("@")
    if not name or ((kit or separator) and not version) or "@" in version:
        return None
    indices = [i for i, f in enumerate(files) if f["name"] == name
               and (not version or f["version"] == version)]
    live = [i for i in indices if not files[i]["bundled"]]
    hits = ([i for i in indices if files[i]["bundled"]] if kit
            else live or (indices if version else []))
    return hits[0] if len(hits) == 1 else None


def first_stable(samples):
    """Prefer the newest final example, retaining dataset order for ties."""
    def version(item):
        meta = item["target"]
        value = meta["version"]
        if (re.fullmatch(r"[0-9]+(?:\.[0-9]+){0,3}", value)
                and item["title"].endswith(f" · iOS {value} ({meta['build']})")):
            return tuple(map(int, value.split(".")))
        return ()
    return max(range(len(samples)), key=lambda i: version(samples[i]))


def geography(sets):
    """Match the exact edition through its verified source and roster.

    A profile's home country, a network prefix and a rule in a country file
    are distinct observations. Never infer one from a display name.
    """
    def ident(t):
        return t["product"] + "/" + t["build"]
    def edition(f):
        return f["name"], f["version"], f["bundled"]
    atlas = asset("FieldAtlas.json")
    regions = asset("MarketEvidence.json")
    system = asset("SystemEvidence.json")
    original = {ident(s["target"]): s for s in sets if not s.get("equivalent")}
    tables = {ident(r["target"]): r for r in atlas["sets"]}
    observed = {ident(r["target"]): r for r in system["sets"]}
    assert len(regions["items"]) == 225 and len(original) == len(tables) == 19
    assert len(observed) == len(sets) == 41
    def where(entry):
        labels = atlas["kinds"][entry].split("|")[2].split(",")
        home = [int(x[4:]) for x in labels if x.startswith("home")]
        if home:
            assert len(home) == 1 and 0 <= home[0] < len(regions["items"])
            return home[0]
        markets = [x[6:] for x in labels if x.startswith("market")]
        if not markets:
            return None
        assert len(markets) == 1 and re.fullmatch(r"(?:[0-9]{3}){1,4}", markets[0])
        codes = {regions["providers"].get(m) for m in re.findall(r"...", markets[0])}
        return next(iter(codes)) if len(codes) == 1 else None
    homes = {}
    for key, sample in original.items():
        table = tables[key]
        assert sample["target"] == table["target"]
        rows = {edition(f):where(item) for f,item in zip(sample["files"],table["indices"],strict=True)}
        assert len(rows) == len(sample["files"])
        homes[key] = rows
    def links(sample):
        key = ident(sample["target"])
        assert observed[key]["target"] == sample["target"]
        if not observed[key]["regions"]:
            return None
        lookup = homes[sample.get("equivalent") or key]
        return [lookup[edition(f)] for f in sample["files"]]
    return dict(directory=regions, policy=system["regions"], extra=system["additional"]), links


def desktop(rendered, sets):
    # Keep raw values for a byte-for-byte regression check. All visible cells
    # are projected by the same C# code as the real application.
    countries, links = geography(sets)
    locations = asset("Regions.json")
    def country(file):
        name = file['name']
        if (file['international'] if file['international'] is not None
                else name in locations['GLOBAL_PROFILES']):
            return 'Международный'
        if name in locations["SPECIAL_REGIONS"]:
            return locations['SPECIAL_REGIONS'][name][0]
        return locations["COUNTRIES"][name.rsplit("_", 1)[-1].upper()]
    series=[]
    names = {r["target"]["product"]+"/"+r["target"]["build"]:r["title"] for r in sets}
    for group in sets:
        target = group['target']
        idx = target['product']+"/"+target['build']
        block = rendered["maps"][idx]
        files = [[f["name"], f["version"], country(f), int(f["bundled"])] for f in group["files"]]
        series.append(dict(title=group["title"], key=idx, hardware=target["hardware"],
                           rows=files, ids=block["indices"], homes=links(group),
                           verifiedWith=names.get(group.get("equivalent",""),""),
                           tablet=target["product"].startswith('iPad')))
    return dict(catalogs=series, pool=rendered["pool"], tablet=rendered["tablet"], countries=countries,
                survey=asset("VersionEvidence.json"), kits=asset("KitOrigins.json"),
                briefs=rendered["briefs"],shortcuts=rendered["shortcuts"],related=rendered["related"],
                paragraphs=rendered["paragraphs"], vectors=rendered["vectors"], schema=rendered["schema"],
                directory=asset('CarrierNetworks.json'), tabletDirectory=asset('TabletNetworks.json'))


def generate(out):
    book = asset("ProfileGuide.json")
    checked = escape(book["date"])
    models = {n["product"]: n["name"] for n in asset("RadioVariants.json")}
    brief = json.loads((root / "dev/Table82.json").read_bytes())
    from runpy import run_path
    reader = run_path(str(root / "dev/guide_readings.py"))
    rendered, sets = reader["main"](packed=True)
    data = {"fields": rendered["fields"]}
    # The operator view filters its own copy, leaving the full roster intact.
    samples = [dict(s) for s in sets if s["target"]["product"].startswith("iPhone")]
    ops = [n for n in book["entries"] if n["id"] != "other"]
    images = {}
    keys = set()
    for net in ops:
        ident = net["id"]
        assert ident in brief and brief[ident][0] == net["choices"][0]["key"]
        keys.update(k for k in [net["native"], *[p["key"] for p in net["choices"]]] if k)
        logo = next((root / "app/Assets/Operators").glob(ident + ".*"))
        kind = "jpeg" if logo.suffix == ".jpg" else "png"
        images[ident] = f"data:image/{kind};base64," + b64(logo.read_bytes())
    names = {key.partition("@")[0] for key in keys}
    for item in samples:
        item["files"] = [f for f in item["files"] if f["name"] in names]
        item["byKey"] = {key: resolved(item["files"], key) for key in keys}
        # Match AccessPointAdvice.Limitation. ProductType numbers are not generations.
        model = models[item["target"]["product"]]
        warnings = item["scopeWarnings"] = {}
        if model.startswith(("iPhone 12", "iPhone 13", "iPhone SE")):
            warnings["t2"] = (f"Выбран {model}. Сверьтесь с общей инструкцией t2 по iOS. "
                              "Для раздачи на этой модели уточните параметры у оператора.")
        if model not in ("iPhone 14", "iPhone 14 Pro"):
            warnings["mega"] = (f"Выбран {model}. Инструкция для другой модели.")
    links = book["fieldLinks"]
    requested = {ref for op in ops for ref in op["refs"]} | {link["source"] for link in links}
    sourced = {key: book["sources"][key] for key in sorted(requested)}
    atlas=desktop(rendered, sets)
    for sample in samples:
        identity=sample["target"]["product"]+"/"+sample["target"]["build"]
        index=next(i for i,s in enumerate(atlas["catalogs"]) if s["key"]==identity)
        sample["atlas"]=index
        lookup={tuple(row[:2]+row[3:]):pos for pos,row in enumerate(atlas["catalogs"][index]["rows"])}
        sample["reads"]=[lookup[(f["name"],f["version"],int(f["bundled"]))] for f in sample["files"]]
    d = dict(ops=ops, brief=brief, logos=images, sources=sourced, fieldLinks=links, s=samples, **atlas,
             fields=data["fields"], start=first_stable(samples),
             order=[0,1,6,18,19,2,3,4,5,16,17,7,8,9,10,20,21,22,11,12,23,24,13,27,14,15,25,26,28,29,30])
    assert len(ops) == 13 and len(d["fields"]) == 31 and sorted(d["order"]) == list(range(len(d["fields"])))
    payload = json.dumps(d, ensure_ascii=False, separators=(",", ":"), sort_keys=True).replace("<", r"\u003c")
    js = (root / "dev/Table82.js").read_text("utf8")
    style = (root / "dev/Table82.css").read_text("utf8")
    policy = (f"default-src 'none'; script-src {integrity(js)}; style-src {integrity(style)}; "
              "img-src data:; connect-src 'none'; base-uri 'none'; form-action 'none'")
    doc = f"""<!doctype html>
<html lang="ru"><head>
<meta charset="UTF-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="{policy}">
<meta name="referrer" content="no-referrer">
<title>Профили и услуги для iPhone и iPad · CarrierPrism 8.14.1</title>
<style>{style}</style></head>
<body><header><div class="wrap"><div class="brand">CarrierPrism <b>8.14.1</b></div><div class="day">{checked} г.</div></div></header>
<main class="wrap">
<nav class="cpmod" aria-label="Раздел гида">
<button type="button" id="ops" aria-pressed="true" aria-controls="opsView">Операторы</button>
<button type="button" id="atlas" aria-pressed="false" aria-controls="atlasView">Все профили</button>
<button type="button" id="market" aria-pressed="false" aria-controls="marketView">Услуги в сети</button>
</nav>
<p id="missingProfile" class="tips warn note" role="status" hidden></p>
<section id="atlasView" hidden>
<h1>Профили по моделям и выпускам ОС</h1>
<p class="lead">Выберите до трёх профилей из одного источника. Выпусков для iPhone и iPad — {len(sets)}. Настройки и пояснения из CarrierPrism работают без интернета.</p>
<div class="apanel">
<label class="selcap">Устройство и выпуск<select id="catalog"></select></label>
<label class="selcap">Поиск профиля<input id="filterFile" type="search" placeholder="Например, t2, MTN или Кипр"></label>
<div class="source-row">
<div id="sources" role="group" aria-label="Источник профилей" hidden>
<button type="button" aria-pressed="true" id="sourceApple" aria-controls="picks allFacts">Каталог Apple</button>
<button type="button" aria-pressed="false" id="sourceKit" aria-controls="picks allFacts">Комплект</button>
</div>
<p class="note" role="status" id="sourceInfo"></p>
</div>
<div class="pickhelper"><p class="note" id="pickStatus" role="status" aria-live="polite"></p>
<div id="quickFiles" hidden></div></div>
<div class="pickers" id="picks"></div>
<div class="history-tools">
<button type="button" class="viewsource" id="compareHistory" aria-haspopup="dialog">Сравнить выпуски</button>
<button type="button" class="viewsource" id="regionFiles" aria-haspopup="dialog">Региональные настройки</button>
<p class="note" id="fileScope"></p></div>
<div class="atlas-tools"><label class="sr">Название параметра, значение или ключ<input id="qField" type="search" placeholder="Параметр, значение или ключ"></label>
<label class="facet"><input id="delta" type="checkbox"> Только отличия</label>
<label class="facet"><input id="notes" type="checkbox"> Пояснения</label></div>
<section id="profileTopics" hidden aria-label="Подробности файлов и справка для SIM оператора"></section>
<p class="note" id="howMany" aria-live="polite"></p>
</div>
<div id="allFacts"></div>
<p class="note">Значения «В ОС», «Правило РФ» и «Правило РБ» относятся к настройкам прошивки. Для части SIM и типов сети могут действовать дополнительные условия. По отсутствию ключа нельзя судить о доступности услуги.</p>
</section>
<section id="marketView" hidden>
<h1>Услуги в сети оператора</h1>
<div class="cpmod" aria-label="Сведения Apple для устройства" role="group"><button type="button" id="marketPhone" aria-pressed="true">iPhone</button><button type="button" id="marketPad" aria-pressed="false">iPad</button></div>
<p class="lead" id="marketTitle"></p>
<p class="note">Здесь перечислены услуги оператора для его собственной SIM. На чужую сеть эти условия не переносятся.</p>
<div class="market-tools"><label class="sr">Поиск сети или услуги<input type="search" id="network" placeholder="Страна, оператор, профиль или услуга"></label>
<div class="slot"><button type="button" id="mBack">Назад</button><button type="button" id="mNext">Далее</button></div></div>
<p id="mCount" class="note" aria-live="polite"></p><div id="networks"></div>
<p class="note">Дата на карточке относится к публикации Apple. Список может быть неполным. Если услуга не перечислена, уточните у оператора поддержку своей модели и тарифа.</p>
</section>
<section id="opsView">
<h1>Профили для SIM России и Беларуси</h1>
<p class="lead">Выберите пример для iPhone и откройте своего оператора. Сравните до трёх профилей, сверьте APN и посмотрите, что проверить на SIM. В подборке {len(samples)} примеров. Если связь устраивает, можно оставить свой профиль.</p>
<div class="bar"><div class="flagset" role="group" aria-label="Страна"><button aria-pressed="true">Все</button><button aria-pressed="false">Россия</button><button aria-pressed="false">Беларусь</button></div>
<input type="search" id="q" placeholder="Оператор, профиль, домен или APN" aria-label="Поиск по оператору, профилю, домену сервера или APN">
<select id="build" aria-label="Модель iPhone и сборка iOS"></select></div>
<noscript><p>Чтобы сравнить профили, откройте файл в браузере с включённым JavaScript. Интернет для сравнения не требуется.</p></noscript>
<section class="panel" aria-label="Операторы">
<div class="grid head"><span>Оператор · <span id="count" aria-live="polite"></span></span><span>Профиль и APN</span><span>С чего начать</span><span>Зачем</span><span>Что учесть</span><span></span></div>
<div id="items"></div>
<div id="nothing" hidden>Совпадений нет. <button id="reset">Сбросить поиск</button></div>
</section>
<div class="foot">
<p><b>Как читать таблицу.</b> В таблице 31 параметр. Цвет выделяет отличия от штатного профиля. Чтобы добавить третий столбец, откройте оператора с двумя доступными вариантами. Число отличий не показывает качество связи. Для каждого значения можно открыть источник. Если параметр отсутствует, в строке указано, что именно проверено. Это не означает, что услуга отключена. Встроенный пример не подтверждает совместимость с вашим iPhone.</p>
<p><b>Где взять APN.</b> Под штатным пакетом указан адрес из файла. Для четырёх сетей без своего пакета в примерах приведён справочный адрес. Уточните его у оператора. В карточках есть инструкции для ручного ввода, когда их удалось подтвердить. Перед изменениями сохраните настройки интернета и раздачи для нужной SIM.</p>
<p>Подборка по <a href="{book['sources']['f6415']['url'].replace('&','&amp;')}" target="_blank" rel="noopener noreferrer">обзору yvl86 и обсуждению на 4PDA</a>. Профили сверены с данными CarrierPrism 8.14.1. Справочник на {checked} года. Ссылки на отзывы и инструкции находятся в карточках. Таблица работает без интернета.</p>
</div></section></main>
<dialog id="research" aria-labelledby="researchTitle">
<div class="research-head"><h2 id="researchTitle"></h2><button type="button" class="shut" id="endResearch" autofocus>Закрыть</button></div>
<div class="research-content" id="researchBody"></div>
</dialog>
<script type="application/json" id="records">{payload}</script><script>{js}</script></body></html>"""
    out.parent.mkdir(exist_ok=True, parents=True)
    out.write_bytes(doc.encode("utf8"))
    print(out.name, out.stat().st_size)


if __name__ == "__main__":
    generate(Path(sys.argv[1]))
