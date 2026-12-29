"""Trace pinned wheels used by the frozen Windows adapter. No network or imports from it."""
from __future__ import annotations

import argparse
import collections
import hashlib
from importlib import metadata
import io
import json
from pathlib import Path, PurePosixPath
import re
import xml.etree.ElementTree as ET
import zipfile


ROOT = Path(__file__).resolve().parents[1]


def canonical(value):
    return re.sub(r"[-_.]+", "-", value).lower()


def pins(text):
    versions = {}
    for line in text.splitlines():
        if line.startswith("#") or not line:
            continue
        match = re.fullmatch(r"([a-zA-Z0-9._-]+)==([a-zA-Z0-9.+!_-]+) --hash=sha256:[a-f0-9]{64}", line)
        if not match or canonical(match[1]) in versions:
            raise ValueError("Invalid or duplicate wheel pin")
        versions[canonical(match[1])] = match[2]
    if not versions:
        raise ValueError("Missing version lock")
    return versions


def notices(path, versions, python):
    """Check all titles, documents and the version index embedded by WPF."""
    with zipfile.ZipFile(path) as files:
        names = files.namelist()
        if len(set(p.casefold() for p in names)) != len(names) or "Versions.txt" not in names or files.testzip():
            raise ValueError("Missing or duplicate component document")
        found = {}
        for line in files.read("Versions.txt").decode("utf-8").splitlines():
            name, _, version = line.partition(" ")
            key = canonical(name)
            if not name or not version or key in found:
                raise ValueError("Invalid Transport version index")
            found[key] = (name, version)
        if {k:v for k, (_,v) in found.items()} != {**versions, "cpython":python}:
            raise ValueError("Transport versions do not match the build inputs")
        docs = collections.defaultdict(set)
        for item in files.infolist():
            name = item.filename
            if name == "Versions.txt":
                continue
            p = PurePosixPath(name)
            if (str(p) != name or len(p.parts)<2 or "\\" in name or ":" in name or ".." in p.parts
                    or p.is_absolute() or not item.file_size or p.suffix.lower() in
                    {".exe",".dll",".bat",".cmd",".js",".ps1",".py",".pyd",".pyc"}):
                raise ValueError("Invalid component document " + name)
            docs[p.parts[0]].add("/".join(p.parts[1:]))
        if set(docs) != {owner for owner, _ in found.values()} or "LICENSE.txt" not in docs["CPython"]:
            raise ValueError("Notice coverage mismatch")
        return {canonical(owner) for owner, names in docs.items() if names == {"METADATA.txt"}}


def packaged(folder, versions):
    """Match the actual included sources, as opposed to all PyInstaller candidates."""
    site = folder / "tmp/kit315/Lib/site-packages"
    dist = folder / "artifacts/portable"
    info = json.loads((folder / "tmp/pi315a/adapter/analysis.json").read_bytes())
    files = json.loads((dist / "engine.json").read_bytes())
    owners, installed = collections.defaultdict(set), {}
    for package in metadata.distributions(path=[str(site)]):
        key = canonical(package.name)
        if key in installed:
            raise ValueError("Two installed distributions with the same name")
        installed[key] = package.version
        for item in package.files or ():
            path = item.locate()
            owners[path].add(key)
    if installed != versions:
        raise ValueError("Installed packages differ from lock")
    used = collections.defaultdict(set)
    def mark(file, category):
        if file == "-":
            return
        path = Path(file)
        if path.is_relative_to(site):
            if len(owners[path]) != 1:
                raise ValueError("Unknown or ambiguous wheel origin " + path.name)
            used[next(iter(owners[path]))].add(category)
    for name, file, _ in info["pure"]:
        if name.split(".")[0] != "tzdata":
            mark(file, "Python")
    matched = set()
    for part in ("binaries", "datas"):
        for name, file, _ in info[part]:
            name = name.replace("\\", "/")
            if name not in files:
                continue
            match = ".dist-info/" in name
            mark(file, "метаданные" if match else "DLL или PYD" if part == "binaries" else "ресурсы")
            matched.add(name)
    if set(files) - matched != {"Adapter.zip", "AppleCatalogs.zip"}:
        raise ValueError("Unaccounted native or data file")
    with zipfile.ZipFile(dist / "EnginePayload.zip") as outer:
        if len(outer.namelist()) != len(files) or set(outer.namelist()) != set(files):
            raise ValueError("Invalid adapter file map")
        for name, expect in files.items():
            if hashlib.sha256(outer.read(name)).hexdigest() != expect:
                raise ValueError("Mismatch in engine file " + name)
        with zipfile.ZipFile(io.BytesIO(outer.read("Adapter.zip"))) as inner:
            if inner.read("Modules.pyz") != (dist / "Modules.pyz").read_bytes():
                raise ValueError("Wrong set of frozen modules")
            for name in inner.namelist():
                if name.startswith("tzdata/"):
                    path, category = site / name, "часовые пояса"
                elif name.startswith("pyi") and name.endswith(".py"):
                    path, category = site / "PyInstaller/loader" / name, "загрузчик"
                else:
                    continue
                if inner.read(name) != path.read_bytes():
                    raise ValueError("Wrong loader or timezone data")
                mark(path, category)
    if not {"pyinstaller","tzdata","pymobiledevice3","cryptography"} <= used.keys():
        raise ValueError("Missing adapter dependency")
    return used


def check_index(report, versions):
    listed = {}
    for key, version in re.findall(r"^\| `([A-Za-z0-9._-]+)` \| ([^ |]+) \|", report, re.M):
        if canonical(key) in listed:
            raise ValueError("Duplicate component row")
        listed[canonical(key)] = version
    if not versions or listed != versions:
        raise ValueError("Update COMPONENTS.md to match the pinned build")


def render(folder=ROOT):
    source = (ROOT / "dev/requirements-315.lock").read_text("utf-8")
    versions = pins(source)
    spelling = {canonical(x):x for x in re.findall(r"^([\w.-]+)==", source, re.M)}
    project = ET.parse(ROOT / "app/CarrierSelector.csproj")
    fx = project.findtext("./PropertyGroup/RuntimeFrameworkVersion")
    lang = project.findtext("./PropertyGroup/LangVersion").split(".")[0]
    sdk = json.loads((ROOT / "global.json").read_bytes())["sdk"]["version"]
    recipe = (ROOT / "dev/build82.ps1").read_text("utf-8-sig")
    python = re.search(r"python[.](\d+\.\d+\.\d+)[.]nupkg", recipe)[1]
    fallback = notices(folder / "artifacts/portable/Transport.zip", versions, python)
    used = packaged(folder, versions)
    if fallback & used.keys():
        raise ValueError("Review terms for a distributed module with only METADATA")
    selected = len(used)
    result = [
        "# Компоненты CarrierPrism для Windows x64", "",
        "В программе откройте **О программе → Лицензии**. Тексты и сведения о версиях доступны без подключения к интернету.",
        "В одном списке собраны материалы для самой программы и для инструментов, которые использовались при сборке.", "",
        "## Интерфейс и среда выполнения", "",
        f"- Интерфейс Windows построен на WPF, C# {lang} и .NET {fx}. Для сборки указан .NET SDK {sdk} с разрешённым обновлением исправлений.",
        f"- Код адаптера работает на CPython {python}. Python и среда .NET входят в комплект.",
        "- Исходный проект [CarrierSelector](engine/ORIGINAL-LICENSE) разработал yvl86. "
        "Сведения о [компонентах исходного проекта](engine/ORIGINAL-THIRD_PARTY_NOTICES.md) относятся к его версии.",
        "- См. [проект WPF](app/CarrierSelector.csproj), [пакеты NuGet](app/packages.lock.json), "
        "[тексты для .NET](app/Assets/Notices), [источники логотипов](app/Assets/Notices/Operators.txt) "
        "и [лицензию флагов](app/Assets/Flag-icons-LICENSE.txt).", "",
        "## Библиотеки адаптера", "",
        f"В среде сборки зафиксировано {len(versions)} пакетов Python. Из {selected} в адаптер попали модули, загрузчик или данные. "
        "Для остальных сохранены сведения в разделе лицензий. "
        "Наличие пакета в перечне не означает, что он запускается при каждом действии.", "",
        "Проверка сопоставляет список импортов и файлы готового адаптера с записями дистрибутивов в среде сборки. "
        "Отдельно проверяются загрузчик и база часовых поясов. "
        "Версии и контрольные суммы указаны в [списке зависимостей](dev/requirements-315.lock). "
        "Этот перечень относится к дистрибутивам Python из списка зависимостей. Внутренние библиотеки могут быть перечислены в документации конкретного пакета.", ""]
    for active, title in ((True, "Файлы в адаптере"), (False, "Остальные пакеты среды сборки")):
        result.extend(["### " + title, "", "| Пакет | Версия | " +
                       ("Что вошло в адаптер" if active else "Материалы в разделе лицензий") + " |",
                       "|---|---|---|"])
        for key in sorted(versions):
            if (key in used) != active:
                continue
            desc = ", ".join(sorted(used[key])) if active else (
                "Только метаданные пакета" if key in fallback else "Документация пакета")
            result.append(f"| `{spelling[key]}` | {versions[key]} | {desc} |")
        result.append("")
    result.extend(["## Как проверить", "",
                   "После [сборки из исходников](BUILD.md) перейдите в каталог `windows` и выполните "
                   "`tmp\\kit315\\python.exe -B dev\\component_inventory.py`. "
                   "Сценарий сверит документ с содержимым собранного адаптера и встроенного архива уведомлений. "
                   "При обновлении зависимостей разработчик может пересоздать этот документ с параметром `--write`.", ""])
    return "\n".join(result)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write", action="store_true", help="Update the source index after dependency review")
    args = parser.parse_args()
    path = ROOT / "COMPONENTS.md"
    actual = render()
    if args.write:
        path.write_text(actual, encoding="utf-8", newline="\n")
    if path.read_text("utf-8") != actual:
        raise ValueError("Review packaged libraries and refresh COMPONENTS.md")
    print("PASS Windows component inventory, notices, payload and source document")


if __name__ == "__main__":
    main()
