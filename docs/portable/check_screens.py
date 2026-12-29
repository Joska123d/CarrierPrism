"""Проверка снимков перед публикацией. Запуск из корня: python docs/portable/check_screens.py

При смене версии заново снимите окна в лаборатории и проверьте содержимое.
Положите исходные PNG и manifest.json в screens<основная><дополнительная>.
В манифесте укажите полную версию, режим теста, исходное имя, размеры и SHA-256.
Проверка фиксирует согласованный набор. Происхождение новых кадров и отсутствие
личных данных перед обновлением манифеста нужно проверять отдельно.
"""

import hashlib
import json
import os
import re
import struct
from pathlib import Path
from urllib.parse import unquote
from xml.etree import ElementTree


PORTABLE = Path(__file__).resolve().parent
ROOT = PORTABLE.parents[1]
IMAGE = re.compile(r"""[^\s<>()\[\]"'`]+\.(?:png|webp|jpe?g|gif)\b""", re.I)
PNG = b"\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR"


def verify_image(path, record):
    if path.is_symlink() or not re.fullmatch(r"[a-zA-Z0-9_-]+\.png", path.name):
        raise ValueError(f"Недопустимый путь к снимку {path}")
    if not record.get("mode") or not re.fullmatch(r"[\w-]+\.png", record.get("source", "")):
        raise ValueError(f"Не указан источник снимка {path.name}")
    data = path.read_bytes()
    if not data.startswith(PNG) or hashlib.sha256(data).hexdigest() != record["sha256"]:
        raise ValueError(f"Изображение {path.name} отсутствует в проверенном наборе")
    if struct.unpack(">II", data[16:24]) != (record["width"], record["height"]):
        raise ValueError(f"Изменились размеры снимка {path.name}")


def references(page, text, allowed):
    for line_no, line in enumerate(text.splitlines(), 1):
        for token in IMAGE.findall(unquote(line)):
            if token not in allowed:
                raise ValueError(f"{page}:{line_no} — ссылка вне текущего набора снимков {token}")
            yield token.rsplit("/", 1)[-1]


def main():
    project = ROOT / "windows/app/CarrierSelector.csproj"
    version = ElementTree.parse(project).findtext(".//Version")
    if not version or not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise ValueError("Не удалось определить версию CarrierPrism")
    folder = PORTABLE / ("screens" + "".join(version.split(".")[:2]))
    manifest = json.loads((folder / "manifest.json").read_text(encoding="utf-8"))
    if manifest["version"] != version or not manifest["screens"] or folder.is_symlink():
        raise ValueError(f"Снимки должны соответствовать версии {version}")
    names = set(manifest["screens"])
    expected = {folder / name for name in names}
    actual = {p for p in PORTABLE.rglob("*") if IMAGE.fullmatch(p.name)}
    if actual != expected:
        raise ValueError(f"Лишние или недостающие файлы {sorted(actual ^ expected)}")
    for name in sorted(names):
        verify_image(folder / name, manifest["screens"][name])

    pages = [ROOT / "README.md", ROOT / "CHANGELOG.md"]
    pages.extend(p for p in PORTABLE.rglob("*") if p.suffix.lower() in {".md", ".html"})
    links = []
    for page in pages:
        allowed = {Path(os.path.relpath(p, page.parent)).as_posix() for p in expected}
        links.extend(references(page.relative_to(ROOT), page.read_text(encoding="utf-8-sig"), allowed))
    if set(links) != names:
        raise ValueError(f"Снимки без ссылок в документации {sorted(names - set(links))}")
    print(f"CarrierPrism {version} · снимков {len(names)} · ссылок {len(links)}")


if __name__ == "__main__":
    main()
