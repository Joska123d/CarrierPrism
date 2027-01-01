# CarrierPrism Cross 8.14.1 · Linux

[Русский](#первый-запуск) · [English](#getting-started) · [GitHub](https://github.com/Joska123d/CarrierPrism/releases/tag/cross-v8.14.1) · [Исходники / Source](https://github.com/Joska123d/CarrierPrism/tree/cross-v8.14.1)

## Первый запуск

**Справочник профилей iPhone и iPad.** Сравнивает настройки без подключения по USB. Программа не меняет устройство. .NET входит в комплект. Устанавливать Python не нужно.

Для настольного Linux с glibc. В сведениях о системе посмотрите архитектуру. Для `x86_64` выберите x64, для `aarch64` — arm64. В файловом менеджере распакуйте архив полностью в новую папку. Внутри неё откройте папку `CarrierPrismCross` и одноимённый исполняемый файл. Нужна графическая сессия X11 или XWayland. В Debian и Ubuntu [Avalonia](https://docs.avaloniaui.net/docs/deployment/linux) использует `libx11-6`, `libice6`, `libsm6` и `libfontconfig1`. Нужны системные библиотеки .NET, включая ICU, и шрифт с кириллицей. Для запроса к GitHub нужны системные сертификаты. Запускайте как обычный пользователь. Файл `.desktop` подходит для систем с настроенным путём к приложению и его значку.

1. Откройте «Устройства и ОС». Укажите модель, версию или код сборки. Флажок «Только с профилями» оставит выпуски с сохранённым каталогом.
2. Откройте «Профили». Найдите оператора или введите `=MTN_cy` для поиска по точному имени. «Прошивка» показывает пакеты этой сборки. Дополнительные примеры находятся в «Комплекте».
3. Выберите «Сравнить с…» или «Версии». Различайте параметры профиля и доступность услуги у оператора. По F1 открываются частые вопросы.

Сеть нужна только при ручном запросе в «Профили → Справочник… → Проверить на GitHub». Для переноса без сети выберите файл `.cprx` до 24 МиБ. Проверьте происхождение, состав и дату. Контрольная сумма подтверждает целостность данных. Она не доказывает авторство или доступность 5G и звонков.

После подтверждения набор примеров и его предыдущая версия хранятся в `CarrierPrismCross/ReferenceData/Reference.cprs`. Для возврата выберите «Предыдущий набор…» или «Встроенные примеры…». Архив из 751 каталога сохраняется. В разделе «Возврат» можно посмотреть локальный отчёт о прошлой операции. Программа не выполняет её повторно.

## Getting started

**Read-only carrier profile guide for iPhone and iPad.** No phone, USB driver or Python installation is needed. The .NET runtime is included.

Use a glibc desktop distribution with an X11 or XWayland session. Choose x64 for `x86_64` or arm64 for `aarch64` as shown in System Information. In your file manager, extract the full archive into a new folder. Start the extracted `CarrierPrismCross/CarrierPrismCross` as an ordinary user. Debian and Ubuntu need the [Avalonia desktop libraries](https://docs.avaloniaui.net/docs/deployment/linux) `libx11-6`, `libice6`, `libsm6`, `libfontconfig1`, .NET system dependencies including ICU and suitable fonts. System CA certificates are needed for GitHub. The desktop entry assumes the executable and icon are on the search path.

1. Open Devices & OS, select the model and find the OS version or build ID. Turn on “With profiles only” to show builds with a saved catalog.
2. Open Profiles and search for a carrier or type `=MTN_cy` for an exact match. Firmware shows the selected build. Bundled examples are separate.
3. Choose Compare with… or Versions. Carrier settings alone cannot guarantee service. Press F1 for the FAQ.

Network access is optional. Select Profiles → Reference… → Check GitHub manually, or open a local `.cprx` file up to 24 MiB. Check the source, contents and date before you apply it. A checksum verifies integrity. It cannot verify authorship or service availability.

After confirmation, the example set and its previous version are stored in `CarrierPrismCross/ReferenceData/Reference.cprs`. Choose Previous set… or Built-in examples… to go back. The archive of 751 catalogs stays intact. Recovery can display a local report from a past operation without executing it.

---

[Лицензии / Notices](Notices/README.md) · [MIT](ORIGINAL-LICENSE) · [CarrierSelector](https://github.com/carrierselector/CarrierSelector) — yvl86
