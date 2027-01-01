"""Проверка снимков перед публикацией. Запуск из корня: python docs/portable/check_screens.py

При смене версии заново снимите окна в лаборатории и проверьте содержимое.
Положите исходные PNG и manifest.json в каталог версии. Например, для 8.14.2
используйте screens8142. В имени должны присутствовать все три числа версии.
В манифесте укажите полную версию, режим теста, исходное имя, размеры и SHA-256.
Проверяются README на двух языках, история версий и страницы docs/portable.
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


# Эти примеры нужны для инструкций о выборе языка, уведомлениях и сети.
EXAMPLES = {
    "Feedback.png": ("faq", "feedback-ru-1180.png"),
    "FeedbackEN.png": ("faq", "feedback-en-1110.png"),
    "Faq.png": ("faq", "faq-ru-1180.png"),
    "FaqEN.png": ("faq", "faq-en-1110.png"),
    "FaqSmall.png": ("faq", "faq-ru-430.png"),
    "FaqSmallEN.png": ("faq", "faq-en-490.png"),
    "SnapshotFiles.png": ("snapshotv2", "snapshot-files.png"),
    "SnapshotTablet.png": ("snapshotv2", "snapshot-tablet.png"),
    "BuildSearch.png": ("pickersearch", "build-number.png"),
    "BuildsEN.png": ("galleryenglish", "choose-os.png"),
    "DeviceSearch.png": ("pickersearch", "two-markets.png"),
    "GlossarySearch.png": ("uxsearch", "glossary-ru.png"),
    "GlossaryEN.png": ("galleryenglish", "glossary-call.png"),
    "AccessPoints.png": ("uxnames", "apn-code.png"),
    "Assignments.png": ("assignments", "Assignments.png"),
    "LanguageEN.png": ("locale", "locale-en-Settings.png"),
    "NetworkLost.png": ("networkmodes", "NetworkLost.png"),
    "ProgramNoticeDemo.png": ("programwatch", "update-wide.png"),
    "ProgramCompactDemo.png": ("programwatch", "update-compact.png"),
}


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
    major, minor, patch = version.split(".")
    folder = PORTABLE / ("screens" + major + minor + patch)
    manifest = json.loads((folder / "manifest.json").read_text(encoding="utf-8"))
    if manifest["version"] != version or not manifest["screens"] or folder.is_symlink():
        raise ValueError(f"Снимки должны соответствовать версии {version}")
    records = manifest["screens"]
    names = set(records)
    for name, origin in EXAMPLES.items():
        record = records.get(name, {})
        if (record.get("mode"), record.get("source")) != origin:
            raise ValueError(f"Проверьте источник снимка для инструкции {name}")
    if len({record["sha256"] for record in records.values()}) != len(records):
        raise ValueError("Один и тот же кадр сохранён под разными именами")
    expected = {folder / name for name in names}
    actual = {p for p in PORTABLE.rglob("*") if IMAGE.fullmatch(p.name)}
    if actual != expected:
        raise ValueError(f"Лишние или недостающие файлы {sorted(actual ^ expected)}")
    for name in sorted(names):
        verify_image(folder / name, manifest["screens"][name])

    pages = [ROOT / "README.md", ROOT / "README.en.md", ROOT / "CHANGELOG.md"]
    pages.extend(p for p in PORTABLE.rglob("*") if p.suffix.lower() in {".md", ".html"})
    links = []
    for page in pages:
        allowed = {Path(os.path.relpath(p, page.parent)).as_posix() for p in expected}
        text = page.read_text(encoding="utf-8-sig")
        refs = list(references(page.relative_to(ROOT), text, allowed))
        if page == ROOT / "README.en.md" and "LanguageEN.png" not in refs:
            raise ValueError("В README.en.md отсутствует пример английского интерфейса")
        links.extend(refs)
    if set(links) != names:
        raise ValueError(f"Снимки без ссылок в документации {sorted(names - set(links))}")
    print(f"CarrierPrism {version} · снимков {len(names)} · ссылок {len(links)}")


if __name__ == "__main__":
    main()
