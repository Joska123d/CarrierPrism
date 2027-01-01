# Сборка Cross 8.14.1 · Build instructions

[Русский](README.md) · [English](README.en.md) · [Проверки / Checks](CHECKS.md) · [Выпуск / Release](https://github.com/Joska123d/CarrierPrism/releases/tag/cross-v8.14.1)

## Подготовка · Requirements

**Русский.** Распакуйте `CarrierPrism-Cross-8.14.1-Source.zip` в новую папку или возьмите тег `cross-v8.14.1`. Выполняйте команды из корня Cross. Для обычной сборки устройство Apple, исходники приложения для Windows и персональные данные не нужны. Внешние зависимости восстанавливаются из NuGet. Версии приложения и проекта проверок зафиксированы в двух файлах `packages.lock.json`. Выбор SDK задан в `global.json`. Создавайте новые файлы и пустые рабочие папки вне исходников.

**English.** Extract `CarrierPrism-Cross-8.14.1-Source.zip` into a new directory or check out `cross-v8.14.1`. Run these commands from the Cross root. A regular build needs no Apple device, Windows app sources or personal data. NuGet supplies the dependencies. Each of the app and check projects has a `packages.lock.json`. The SDK policy is in `global.json`. Use fresh output files and empty work directories outside the source.

| Инструмент / Tool | Проверенная версия / Tested version |
| --- | --- |
| .NET SDK | 11.0.101 |
| .NET runtime | 10.0.16 |
| Avalonia | 12.2.2 |
| Python | 3.15 |
| Node.js · только проверка HTML / browser tests only | 26.13.1 |

## Пакеты · Desktop builds

```sh
python -I -B build.py linux-x64 linux-arm64 --out ../Packages
python -I -B build.py win-x64 --out ../Packages
```

Без аргументов сборщик использует текущую систему. Ключ `--all` выбирает шесть целей. Перед упаковкой сборщик читает лицензии, сверяет компоненты, формирует папку `Notices` и записывает SHA-256 в папку выпуска. Повторный запуск в той же родительской папке создаст новый подкаталог. Проверяйте на целевой ОС и сравнивайте с контрольными суммами именно своей сборки. Даты файлов и служебные данные упаковки могут отличаться.

With no targets the script selects the current platform. Use `--all` for all six targets. The script checks dependencies, prepares `Notices` and writes SHA-256 checksums in the release directory. Each build creates a new subdirectory. Run the app on its target OS and verify against that build's own manifest. Archive timestamps and packaging metadata may vary.

## Запуск тестов · Running checks

Распакуйте готовый архив и откройте терминал внутри каталога `CarrierPrismCross`. Для второй проверки нужна графическая сессия. Программа использует временную папку, тестовые данные и окно, которое закрывается после проверки.

Extract the archive and open a terminal in `CarrierPrismCross`. The second check needs a graphical session. It uses a temporary directory, fixtures and a window that closes after the check.

```sh
./CarrierPrismCross --self-test
./CarrierPrismCross --window-test
```

Расширенная проверка из исходников на Windows x64 в PowerShell. Каталог для снимков должен быть пустым. Для выборочной сетевой проверки можно добавить команду `& $check --verify-release <SHA256>` с хешем CPRX из актуального выпуска Cross. Её результат относится к этому выпуску и изменится после обновления справочника.

For the extended test run in Windows x64 PowerShell, start with an empty screenshot directory. Optionally use `& $check --verify-release <SHA256>` with the CPRX digest in the current Cross release to test the live feed. That check follows the current release and will change with new reference data.

```powershell
dotnet restore check/Check.csproj --locked-mode --configfile NuGet.Config
dotnet build check/Check.csproj -c Release -r win-x64 --no-restore
$check = ".\check\bin\Release\net10.0\win-x64\Check.exe"
New-Item -ItemType Directory -Path ..\Screens
& $check ..\Screens check\Cases
& $check check\Cases --boundaries
```

## HTML и проверка данных · HTML and data checks

```sh
python -I -B browser/build.py ../Cross.html
dotnet run --project index/Index.csproj -c Release -- ../Review.json ../Examples
```

Первая команда создаёт один автономный HTML. Если доступен Node.js, перед сохранением выполняется `browser/test.cjs`. Вторая команда независимо проверяет примеры и выгружает их состав. [Как открыть HTML](BROWSER.md).

The first command builds a standalone HTML file and runs `browser/test.cjs` if Node.js is available. The second independently checks the examples and exports their contents. [Opening the guide](BROWSER.md).

## Сверка с Windows · Optional Windows parity check

Для этой дополнительной проверки на Windows x64 нужен архив `CarrierPrism-8.14.1-source-and-tests.zip` из [основного выпуска](https://github.com/Joska123d/CarrierPrism/releases/tag/v8.14.1). Соберите в его папке основную версию по её `BUILD.md`. Ниже `..\Windows8141` — папка с файлом `Source.sha256` и каталогом `artifacts\portable`. Используйте отдельную новую папку `..\Export8141`. Сценарий сверяет манифест, выбранные исходники и три публичные таблицы, копирует только нужные файлы и задаёт отдельную точку входа. Телефон, USB и папка Data не используются.

For this extra test on Windows x64, extract `CarrierPrism-8.14.1-source-and-tests.zip` from the [main release](https://github.com/Joska123d/CarrierPrism/releases/tag/v8.14.1) and follow its `BUILD.md` first. In this example `..\Windows8141` contains `Source.sha256` and `artifacts\portable`. Use a new directory for `..\Export8141`. Preparation validates the manifest, selected sources and three public tables. It copies only the needed files and selects a separate entry point. The export reads no phone, USB connection or Data folder.

```powershell
python -I -B packaging/guide/prepare.py ..\Windows8141 ..\Windows8141\artifacts\portable ..\Export8141
$stage = "..\Export8141"
dotnet restore "$stage\app\CarrierSelector.csproj" --locked-mode --configfile "$stage\NuGet.Config"
dotnet build "$stage\app\CarrierSelector.csproj" -c Release --no-restore
$export = "$stage\app\bin\Release\net10.0-windows\win-x64\CarrierPrism.exe"
& $export ..\NewNotes.json.gz .\app\Assets\ArchiveProfiles.json.gz ..\NewPairs.json
& $export --guide ..\Examples.cprx
```

Сопоставляйте данные из `NewNotes.json.gz`, `NewPairs.json` и `Examples.cprx` с `app/Assets/ArchiveNotes.json.gz`, `check/Cases/WindowsPairs.json` и `check/Cases/Full.cprx`. Время создания CPRX и зависящая от него контрольная сумма будут другими. Не подменяйте данные в рабочем комплекте. Архив прошивок встроен в исходники. Эти команды не скачивают исходные прошивки Apple.

Compare the contents of `NewNotes.json.gz`, `NewPairs.json` and `Examples.cprx` with `app/Assets/ArchiveNotes.json.gz`, `check/Cases/WindowsPairs.json` and `check/Cases/Full.cprx`. The CPRX timestamp and its dependent checksum will differ. Keep the working copy intact. The source includes the catalog snapshot. These commands do not download Apple firmware.
