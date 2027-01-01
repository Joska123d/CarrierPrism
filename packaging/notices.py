"""Build the CarrierPrism notice folder from the project's locked inputs. No network access."""
from __future__ import annotations

import argparse
import base64
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import stat
from xml.etree import ElementTree as ET
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
PROJECT = HERE.parent
DEFAULT_PACKAGES = PROJECT.parent / "PrismBuild" / "packages"
LOCK = PROJECT / "app" / "packages.lock.json"
PROJECT_FILE = PROJECT / "app" / "CarrierPrism.csproj"
ORIGINAL = PROJECT / "ORIGINAL-LICENSE"
OUTPUT = PROJECT / "Notices"
# Local copies for dependencies whose .nupkg contains an SPDX identifier only.
# Recheck the upstream text before changing any pinned project version.
UPSTREAM = {
    "Avalonia-MIT.txt": (
        "https://github.com/AvaloniaUI/Avalonia/blob/544998eebf83ef4682b3201b40118a5554f9a69d/licence.md",
        "213814d306090074d234d760239ff0f67eb9b8d20eefb4d5631bb39dbe0b769b",
    ),
    "Inter-OFL.txt": (
        "https://github.com/rsms/inter/blob/0a5106e0b/LICENSE.txt",
        "4d7d9c95e7d7f2f0ebf76d5e0b344826b74e903a34028ee18ab54bb639e45906",
    ),
    "Avalonia-BuildServices-MIT.txt": (
        "https://github.com/AvaloniaUI/Avalonia.BuildServices/blob/685c3525eec51a4e96903c1b163b5a0c6aaf2709/LICENSE",
        "94162c40c663bd96ec1b870e6aba6ef0a43f44c9eb500807e7965e7078f6dc47",
    ),
    "MicroCom-MIT.txt": (
        "https://github.com/kekekeks/MicroCom/blob/cd2fa3c89525fbe7b46bd13f9ec8c77bd829e815/LICENSE",
        "6ee769c9ac4dac9abb16b98b1341e9528ff9f4ab685481410d3376d14148f3a9",
    ),
    "Tmds-DBus-MIT.txt": (
        "https://github.com/tmds/Tmds.DBus/blob/b4a7fed0b878f74cb54f7cca84d2889af4e596ba/COPYING",
        "aca3b49277abcc7886ccb2f115603a9f5b15fc3f96019a10c00f2974098b210c",
    ),
}
LEGAL = re.compile(r"(?:licen[cs]e|copying|notice|credits|third[-_. ]?party|copyright|^ofl\b)", re.I)


def require(ok, message):
    if not ok:
        raise ValueError(message)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def inputs(*, allow_publish_target=False):
    project = ET.parse(PROJECT_FILE)
    tfm = project.findtext(".//TargetFramework")
    version = project.findtext(".//RuntimeFrameworkVersion")
    rids = project.findtext(".//RuntimeIdentifiers").split(";")
    require(tfm == "net10.0" and version.startswith("10."), "review the new .NET release first")
    require(len(rids) == len(set(rids)) and all(re.fullmatch(r"(linux|osx|win)-(arm64|x64)", rid)
                                                 for rid in rids), "review the target platforms")
    targets = json.loads(LOCK.read_bytes())["dependencies"]
    all_targets = {tfm, *(tfm + "/" + r for r in rids)}
    if allow_publish_target:
        # A per-RID publish may write a temporary subset of the restored lock.
        # The complete set of package identities and lock hashes is still checked below.
        require(tfm in targets and set(targets) <= all_targets, "unexpected publish target")
    else:
        require(set(targets) == all_targets, "restore all target platforms before generating Notices")
    packages = {}
    for framework, rows in targets.items():
        for name, info in rows.items():
            key = (name, info["resolved"])
            value = packages.setdefault(key, {"lockHash": info["contentHash"], "scopes": []})
            require(value["lockHash"] == info["contentHash"], f"lock hash conflict: {name}")
            value["scopes"].append(framework + " " + info["type"])
    for dep in project.iter("PackageReference"):
        key = (dep.get("Include"), dep.get("Version"))
        require(key in packages and tfm + " Direct" in packages[key]["scopes"],
                f"direct package missing in lock: {key}")
    for rid in rids:
        for kind in ("Host", "Runtime"):
            packages[(f"Microsoft.NETCore.App.{kind}.{rid}", version)] = {
                "lockHash": None, "scopes": [f"{rid} {kind}"],
            }
    return version, sorted(rids), dict(sorted(packages.items()))


def read_external(filename):
    url, digest = UPSTREAM[filename]
    data = (HERE / "licenses" / filename).read_bytes()
    require(sha(data) == digest, f"upstream notice differs: {filename}")
    return data, url


def add_text(payload, filename, data):
    require(data and re.fullmatch(r"[A-Za-z0-9._-]+", filename), f"unexpected document: {filename}")
    data.decode("utf-8-sig")
    name = "licenses/" + filename
    require(payload.setdefault(name, data) == data, f"notice collision: {name}")
    return name


def nupkg_info(file, lock_hash):
    raw = hashlib.sha512()
    with file.open("rb") as src:
        for chunk in iter(lambda: src.read(1048576), b""):
            raw.update(chunk)
    digest = base64.b64encode(raw.digest()).decode("ascii")
    require(digest == Path(str(file) + ".sha512").read_text("ascii").strip(),
            f"NuGet archive digest mismatch: {file.name}")
    # NuGet contentHash is separate from the byte digest of the signed archive.
    content_hash = json.loads((file.parent / ".nupkg.metadata").read_bytes())["contentHash"]
    require(lock_hash is None or content_hash == lock_hash, f"NuGet metadata differs from lock: {file.name}")
    return digest


def read_package(packages, name, version, refs, payload):
    require(all(re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.+-]+", x) for x in (name, version)), "bad package ID")
    filename = f"{name}.{version}.nupkg".lower()
    source = packages / name.lower() / version.lower() / filename
    digest = nupkg_info(source, refs["lockHash"])
    result = {"id": name, "version": version, "scopes": sorted(refs["scopes"]),
              "archive": filename, "archiveSha512": digest, "lockContentHash": refs["lockHash"],
              "files": []}
    with ZipFile(source) as pkg:
        spec, = [f for f in pkg.namelist() if f.endswith(".nuspec") and "/" not in f]
        require(len(set(pkg.namelist())) == len(pkg.namelist()), "duplicate archive member")
        fields = {e.tag.split("}")[-1]: e for e in ET.fromstring(pkg.read(spec)).find("{*}metadata")}
        require(fields["id"].text.lower() == name.lower() and fields["version"].text == version,
                f"package identity differs: {filename}")
        license_field = fields["license"]
        kind, declared = license_field.get("type"), license_field.text.strip()
        require(kind in ("file", "expression") and (kind == "file" or declared == "MIT"),
                f"license needs review: {filename}")
        repository = fields["repository"]
        result.update({
            "authors": fields["authors"].text, "copyright": fields["copyright"].text,
            "license": {"type": kind, "value": declared},
            "repository": repository.get("url"), "commit": repository.get("commit"),
        })
        declared_file = declared if kind == "file" else None
        found = False
        for member in sorted(pkg.namelist()):
            leaf = PurePosixPath(member).name
            if member != declared_file and not LEGAL.search(leaf):
                continue
            data = pkg.read(member)
            found |= member == declared_file or leaf.lower().startswith(("license", "licence", "copying"))
            prefix = "dotnet" if name.startswith("Microsoft.NETCore.") else (
                "angle" if name == "Avalonia.Angle.Windows.Natives" else "graphics")
            stem = "LICENSE" if leaf.lower().startswith(("license", "licence", "copying")) else "NOTICES"
            output = add_text(payload, f"{prefix}-{stem}-{sha(data)[:12]}.txt", data)
            result["files"].append({"source": "nupkg", "member": member, "file": output})
        require(not declared_file or declared_file in pkg.namelist(), f"missing declared file: {filename}")
        if not found:
            require(declared == "MIT", f"missing license text: {filename}")
            repo = repository.get("url").removesuffix("/").removesuffix(".git")
            link = repo + "/blob/" + repository.get("commit") + "/"
            candidates = [k for k, (url, _) in UPSTREAM.items() if url.startswith(link)]
            require(len(candidates) == 1, f"recheck the upstream release: {name}")
            original = candidates[0]
            text, url = read_external(original)
            result["files"].append({"source": "upstream", "url": url, "file": add_text(payload, original, text)})
        if name == "Avalonia.Fonts.Inter":
            member = "lib/net10.0/Avalonia.Fonts.Inter.dll"
            dll = pkg.read(member)
            evidence = [
                "Version 3.019;git-0a5106e0b",
                "Copyright 2020 The Inter Project Authors (https://github.com/rsms/inter)",
                "licensed under the SIL Open Font License, Version 1.1",
            ]
            require(all(x.encode("utf-16be") in dll for x in evidence), "review changed Inter font metadata")
            text, url = read_external("Inter-OFL.txt")
            result["files"].append({"source": "embedded-font", "member": member, "metadata": evidence,
                                    "url": url, "file": add_text(payload, "Inter-OFL.txt", text)})
    return result


def index(records, rids, sdk_version, payload):
    def row(record):
        declared = record["license"]
        license_text = declared["value"] if declared["type"] == "expression" else "См. файл " + declared["value"]
        links = []
        for f in record["files"]:
            document = f["file"]
            if f["source"] == "embedded-font":
                label = "Inter · OFL 1.1"
            elif "NOTICES" in document:
                label = "Уведомления"
            else:
                label = "Лицензия"
            links.append(f"[{label}]({document})")
        copyright_line = record["copyright"].replace("|", "&#124;")
        return (f"| {record['id']} | {record['version']} | {license_text} | "
                f"{copyright_line} | {' · '.join(links)} |")

    def table(runtime):
        lines = ["| Компонент | Версия | Заявлено в NuGet | Уведомление об авторских правах | Документы |",
                 "| --- | --- | --- | --- | --- |"]
        lines += [row(r) for r in records if (r["lockContentHash"] is None) == runtime]
        return "\n".join(lines)

    source_links = "\n".join(
        f"- [{filename}](licenses/{filename}) · [Оригинал]({url})"
        for filename, (url, _) in sorted(UPSTREAM.items()) if "licenses/" + filename in payload)
    return f"""# CarrierPrism Cross · Лицензии и уведомления

**Автор исходного проекта CarrierSelector — yvl86.** Файл [ORIGINAL-LICENSE](ORIGINAL-LICENSE) сохранён без изменений. Упоминания пакетов Apple и библиотек Python в нём относятся к описанию исходного проекта. Здесь перечислены зависимости автономного справочника CarrierPrism Cross.

## Как читать список

Список общий для {len(rids)} вариантов сборки. Он включает прямые и транзитивные зависимости из `packages.lock.json`, в том числе средства сборки и пакеты для других платформ. Состав отдельного ZIP может быть меньше. Упоминание WebAssembly в зависимостях не означает выпуск веб-версии.

Поля лицензии и авторских прав перенесены из манифестов NuGet. Файлы лицензий и уведомлений сохранены в исходном виде. Одинаковые файлы хранятся в одном экземпляре. Для пакетов с идентификатором MIT без текста в архиве добавлены лицензии из соответствующих версий исходных проектов. Для ANGLE сохранён файл LICENSE, указанный самим пакетом.

**Шрифт Inter.** Лицензия MIT относится к пакету Avalonia.Fonts.Inter. Внутри него используется шрифт Inter версии 3.019. Copyright 2020 The Inter Project Authors (https://github.com/rsms/inter). Для шрифта прилагается [SIL Open Font License 1.1](licenses/Inter-OFL.txt).

## Пакеты проекта

{table(False)}

## Среда выполнения и загрузчики .NET {sdk_version}

Платформы проекта — {", ".join(rids)}. Загрузчики Host и среды Runtime определены по `RuntimeIdentifiers` и `RuntimeFrameworkVersion` в файле проекта.

{table(True)}

## Источники дополнительных документов

{source_links}

В [manifest.json](manifest.json) указаны исходные имена пакетов, версии, контрольные суммы и расположение документов. Для файлов из NuGet указан путь внутри архива. Для текстов из проектов приведены ссылки на конкретную ревизию. Файлы можно читать без подключения к интернету.
""".encode("utf-8")


def generate(packages):
    version, rids, pins = inputs()
    payload = {"ORIGINAL-LICENSE": ORIGINAL.read_bytes()}
    records = [read_package(packages, name, ver, refs, payload) for (name, ver), refs in pins.items()]
    payload["README.md"] = index(records, rids, version, payload)
    manifest = {
        "project": "CarrierPrism Cross",
        "original": {"name": "CarrierSelector", "author": "yvl86", "licenseFile": "ORIGINAL-LICENSE"},
        "targetRuntimes": rids, "runtimeFrameworkVersion": version,
        "lockFileSha256": sha(LOCK.read_bytes()), "packages": records,
        "sha256": {name: sha(data) for name, data in sorted(payload.items())},
    }
    payload["manifest.json"] = (json.dumps(manifest, indent=2, ensure_ascii=False) + "\n").encode("utf-8")
    return payload


def check_folder(payload, complete):
    # Never follow links, or delete unrelated files left in the destination.
    def check_path(p, directory):
        mode = p.lstat()
        require(not getattr(mode, "st_file_attributes", 0) & 0x400
                and (stat.S_ISDIR(mode.st_mode) if directory else stat.S_ISREG(mode.st_mode)),
                f"unexpected output type: {p.name}")

    if OUTPUT.exists() or OUTPUT.is_symlink():
        check_path(OUTPUT, True)
        for p in OUTPUT.iterdir():
            if p.name == "licenses":
                check_path(p, True)
                for f in p.iterdir():
                    check_path(f, False)
                    require("licenses/" + f.name in payload, f"unexpected file: {f.name}")
            else:
                check_path(p, False)
                require(p.name in payload, f"unexpected file: {p.name}")
    if complete:
        for name, data in payload.items():
            require((OUTPUT / name).read_bytes() == data, f"unverified notice: {name}")


def read_notices() -> dict[str, bytes]:
    """Return checked ZIP member names and bytes without writing or reading the NuGet cache."""
    manifest_path = OUTPUT / "manifest.json"
    for path in (OUTPUT, manifest_path):
        require(not path.is_symlink() and not getattr(path.lstat(), "st_file_attributes", 0) & 0x400,
                f"unexpected link: {path.name}")
    raw = manifest_path.read_bytes()
    manifest = json.loads(raw)
    version, targets, pins = inputs(allow_publish_target=True)
    require(manifest["runtimeFrameworkVersion"] == version
            and manifest["targetRuntimes"] == targets, "regenerate Notices for this project")
    docs = manifest["sha256"]
    expected = {"README.md", "ORIGINAL-LICENSE"}
    require([(r["id"], r["version"]) for r in manifest["packages"]] == list(pins),
            "wrong package inventory in Notices")
    for record in manifest["packages"]:
        require(record["lockContentHash"] == pins[(record["id"], record["version"])]["lockHash"],
                "NuGet dependency hash changed")
        require(record["files"], "missing license document")
        for item in record["files"]:
            name = item["file"]
            require(re.fullmatch(r"licenses/[A-Za-z0-9][A-Za-z0-9._-]*\.txt", name),
                    "invalid notice path")
            expected.add(name)
    require(set(docs) == expected, "missing or unreferenced notice")
    check_folder(expected | {"manifest.json"}, False)
    payload = {"Notices/manifest.json": raw}
    for name in sorted(expected):
        data = (OUTPUT / name).read_bytes()
        require(sha(data) == docs[name], f"notice digest mismatch: {name}")
        payload["Notices/" + name] = data
    require(payload["Notices/ORIGINAL-LICENSE"] == ORIGINAL.read_bytes(), "original license differs")
    return dict(sorted(payload.items()))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--packages", type=Path, default=DEFAULT_PACKAGES,
                        help="local NuGet global packages folder used for this restore")
    parser.add_argument("--check", action="store_true", help="verify Notices without writing")
    args = parser.parse_args()
    payload = generate(args.packages)
    check_folder(payload, False)
    if not args.check:
        (OUTPUT / "licenses").mkdir(parents=True, exist_ok=True)
        for name, data in payload.items():
            path = OUTPUT / name
            if not path.exists() or path.read_bytes() != data:
                path.write_bytes(data)
    check_folder(payload, True)
    require(read_notices() == {"Notices/" + name: data for name, data in payload.items()},
            "notice payload is not reproducible")
    manifest = json.loads(payload["manifest.json"])
    print(json.dumps({"packages": len(manifest["packages"]), "files": len(payload),
                      "manifestSha256": sha(payload["manifest.json"]), "verified": True}))


if __name__ == "__main__":
    main()
