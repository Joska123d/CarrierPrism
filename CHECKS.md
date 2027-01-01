# CarrierPrism Cross 8.14.1 · Проверки / Validation

[Русский](README.md) · [English](README.en.md) · [Сборка / Build](BUILD.md) · [Выпуск / Release](https://github.com/Joska123d/CarrierPrism/releases/tag/cross-v8.14.1)

## Проверенные комплекты · Tested packages

| Система / Target | Сборка и архив / Built and inspected | Запуск и окно / Launched and rendered | Локальный импорт, сравнение и возврат / Import, compare and restore | Без сети / Offline |
| --- | --- | --- | --- | --- |
| Windows x64 | ✓ | Windows 11 | ✓ | Локальные данные, сеть ОС доступна / Local data with host online |
| Linux x64 | ✓ | Debian 13 · QEMU · Xvfb | ✓ | Сеть отсутствовала / No NIC |
| Linux ARM64 | ✓ | Debian 13 · QEMU · Xvfb | ✓ | Сеть отсутствовала / No NIC |
| Windows ARM64 | ✓ | — | — | — |
| macOS Intel | ✓ | — | — | — |
| macOS Apple silicon | ✓ | — | — | — |

**Русский.** Прочерк означает, что этот запуск не проверен. Три такие сборки остались локальными. Для macOS также не подтверждены подпись Developer ID и нотариальное заверение. Файлы для Linux запускались в эмуляции обеих архитектур, на виртуальном экране. Скорость на физическом оборудовании и системный выбор файлов во всех графических средах не измерялись.

**English.** A dash means the test was not performed. Those three builds remain local. Developer ID signing and notarization have not been established for macOS. Both Linux architectures ran under emulation on a virtual display. This does not measure native hardware performance or verify each desktop's file chooser.

## Что проверено

- Для шести комплектов проверены состав архивов, архитектура исполняемых файлов, библиотеки, лицензии и контрольные суммы. Для трёх опубликованных комплектов пройдены по 35 встроенных проверок и по 13 проверок настоящего окна. Во время оконного теста отрисованы две разные страницы. Проверены предварительный просмотр, приём набора примеров, сравнение и возврат предыдущего набора.
- Windows x64. Проверены светлая и тёмная темы, русский и английский языки, разные размеры окна, отмена выбора файла, путь с кириллицей, повреждённые наборы и отчёты. В автоматических тестах проверен 41 сценарий сетевого обновления на моделируемых ответах. Для загрузки обновлений нужен отдельный запрос пользователя.
- В 751 каталоге сохранены 372 920 строк, по 31 параметру в каждой. Из 19 примеров повторно сверены 12 183 строки, включая шесть дополнительных строк в трёх наборах. Примеры пересекаются с каталогами. Их нельзя складывать для подсчёта уникальных профилей.
- Для настольного Cross и HTML проверены 1 880 пар из основной версии Windows. В 1 129 парах различались настройки центра MMS. Сами адреса в тестовые метки не переносятся. Отсутствие значения и явно выключенная опция различаются. По одной только разнице в пояснениях к отсутствующему значению отличия не считаются.
- В браузере проверены поиск, сравнение, история версий, обе темы оформления и оба языка, фильтр, словарь, Esc, переключение iPhone и iPad. Проверены узкие окна шириной 320 и 390 точек. Физические iPhone, iPad и Safari в этой проверке не использовались.

## What was checked

- All six archives were checked for member names, launcher architecture, libraries, licenses and checksums. Each published desktop build passed 35 built-in checks and 13 live window checks. The window test rendered two different screens and exercised preview, reference import, comparison and rollback.
- Windows x64 checks covered light and dark modes, both languages, several window sizes, file picker cancellation, Cyrillic paths, damaged reference files and reports. The test suite also covered 41 update cases using simulated responses. An update requires an explicit request.
- The 751 catalogs hold 372,920 rows with 31 fields each. The 19 examples were matched across 12,183 rows, including six bundled rows in three sets. Examples overlap the catalogs and should not be added to count unique profiles.
- The desktop and HTML editions matched 1,880 comparison cases from the main Windows app. In 1,129 pairs the MMS center settings differed. The comparison labels do not contain the original addresses. A missing value differs from an explicit off setting. A change in the explanation alone does not make two missing values different.
- Browser checks covered search, comparison, versions, both languages and themes, filtering, glossary, Esc, and switching between iPhone and iPad. Narrow windows of 320 and 390 CSS pixels were tested. These checks did not use physical Apple devices or Safari.

**Ограничения / Limits.** Cross открывает справочные данные и отчёты. Никаких записей по USB, полевых тестов сети или подтверждения услуг оператора. Cross reads reference data and reports. It does not write over USB, run network field tests or confirm carrier service.
