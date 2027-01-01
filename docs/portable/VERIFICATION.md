# Проверка CarrierPrism 8.14.1

[English](#english) · [Результаты 8.14.0](https://github.com/Joska123d/CarrierPrism/blob/v8.14.0/docs/portable/VERIFICATION.md) · [Как собрать](../../windows/BUILD.md) · [Тесты](../../windows/qa) · [Контрольные суммы](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.1/SHA256SUMS.txt)

- Две сборки из одного набора исходников дали одинаковые EXE и ZIP, включая все 163 элемента с метаданными. Базовых проверок в каждой сборке — 906. В отдельном запуске с образцами данных Apple прошли все тесты (912). Результаты пересекаются.
- Пройдено 392 режима Windows, включая десять сетевых и длительное испытание. Дополнительно проверены 24 варианта перехода, в том числе с двух Preview. При четырёх специально прерванных заменах файлов в тестовых папках прежние версии удалось восстановить.
- Окно из портативного EXE работало 8 часов. Выполнено 5 735 измерений. Отдельно проверяли чтение кеша 6 часов и переходы по интерфейсу 2 часа. На стенде интерфейса выполнено 29 128 переходов. После каждого прогона проверены завершение вспомогательных процессов и целостность контрольных данных.
- В гиде проверены порядок трёх профилей, отмена выбора и фильтр VoWiFi. В «Загрузках» и гиде отдельно сверили поиск по каталогу Apple и по комплекту приложения. В Мастере проверили полную подсказку на обоих языках и сопоставили значения для 34 параметров трёх профилей в тексте и таблице. В английской таблице адреса центров MMS заменены разными буквами. [Примеры гида](Operators.md#pickthree)

## Что проверили

- **Две SIM.** Тестовые линии t2 и МегаФона на iPhone 17 Pro с iOS 27.2.1 (24B156) и iOS 27.3 (24C69). Проверили смену порядка, две линии одного оператора, неполное чтение, отсутствие версии, номера 73.0 и 73.0.0 и изменения файлов при совпадении номера. [История SIM](screens8141/SnapshotHistory.png) · [Сравнение файлов](screens8141/SnapshotFiles.png)
- **История.** Во время сохранения другая операция пыталась записать файл или заменить его. Проверили отказ от устаревшей записи и сохранность более свежих данных. Проверки проводили на локальных копиях.
- **Справка.** Двадцать ответов на двух языках, поиск, переключение языка и работа без сети. [Частые вопросы](FAQ.md) · [Обычное окно](screens8141/Faq.png) · [Узкое окно](screens8141/FaqSmall.png)
- **Каталоги.** Проверили 751 каталог, варианты прошивок для 65 аппаратных конфигураций и 24 пакета из двух выпусков iOS на одной аппаратной плате. В части испытаний специально создавали ошибки и неполные ответы. Для iPad Wi-Fi + Cellular оцениваются параметры мобильных данных.
- **Дополнительный прогон.** Выполнено 100 000 автоматизированных сценариев по десяти направлениям. После исключения повторов их заново проверили на окончательных исходниках. Повторный запуск в число не добавлялся. Эта выборка показывает поведение кода в заданных условиях. По ней нельзя оценить долю неисправных устройств.

## Границы проверки

Тесты выполнялись на Windows 11 x64. Windows 10 отдельно на компьютере с этой системой в данном прогоне не запускали. Для USB использовались имитации. На реальные iPhone и iPad ничего не записывали. Работа VoWiFi, VoLTE, SMS, 5G и раздачи интернета зависит и от сети. Успешная проверка файлов не обещает доступность услуги.

**Запуск из перенесённой папки.** Все пять запусков по обычным и расширенным путям на одном диске прошли без прав администратора. Настройки сохранились. Отдельно проверили служебный путь с идентификатором тома (GUID). Windows прочитала файлы, но отклонила запуск с кодом 87. В таком случае откройте папку через букву диска в Проводнике и запустите `CarrierPrism.exe`. Перенос на другой физический диск не проверяли.

Имя штатного профиля после перезагрузки само по себе не доказывает, что старое назначение AirLift снято. Универсального подтверждённого способа снять его без сброса устройства или замены SIM в этом выпуске нет. [Что можно проверить при восстановлении](Recovery.md)

## Сравнение с 8.14.0

Обе версии запускали по очереди на одном компьютере, затем повторили в обратном порядке. Всего по 212 измерений на версию, без прогревочных запусков. В таблицах показаны медиана, [минимум–максимум] и 95-й процентиль. Для десяти измерений этот процентиль совпадает с максимумом. Изменение рассчитано по медианам. Меньшее время означает более быструю работу.

Запуск и чтение кеша измеряли в EXE из ZIP. Для четырёх действий в окне использовали отдельные сборки WPF с одними и теми же данными. Файловый кеш Windows не очищали. Время указано в миллисекундах.

| Действие | Повторов на версию | 8.14.0 | 8.14.1 | Изменение |
|---|---:|---:|---:|---:|
| Запуск в новой папке | 10 | 3100,64 [2665,26–3246,09], p95 3246,09 | 2954,03 [2600,85–4710,00], p95 4710,00 | -4,7% |
| Повторный запуск | 10 | 702,41 [670,43–769,28], p95 769,28 | 698,83 [684,38–713,24], p95 713,24 | -0,5% |
| Открытие каталога | 30 | 24,37 [19,67–52,10], p95 50,96 | 22,44 [19,51–53,68], p95 52,65 | -7,9% |
| Поиск MobiCom_mn | 30 | 8,62 [5,94–16,74], p95 13,02 | 8,51 [6,35–21,67], p95 20,97 | -1,3% |
| Сброс поиска | 30 | 21,29 [16,56–65,83], p95 58,65 | 23,03 [18,30–64,60], p95 54,63 | +8,2% |
| Открытие сравнения | 30 | 19,10 [14,12–34,25], p95 34,06 | 20,03 [15,71–48,34], p95 36,70 | +4,9% |
| Кеш iPhone 17 Pro · iOS 27.2.1 (24B156) | 24 | 100,22 [96,91–122,77], p95 119,06 | 101,31 [96,58–105,75], p95 103,61 | +1,1% |
| Кеш iPhone 17 Pro · iOS 27.3 (24C69) | 24 | 127,50 [122,11–132,31], p95 131,34 | 129,93 [126,03–144,70], p95 142,09 | +1,9% |
| Кеш iPad Pro 11″ (M5) · iPadOS 27.3 (24C69) | 24 | 28,45 [26,28–29,42], p95 29,29 | 28,37 [27,32–30,37], p95 30,29 | -0,3% |

В обеих сериях время по медиане уменьшилось для 3 из 9 операций и увеличилось для 2 из 9. В остальных случаях результат зависел от серии или время совпало. Медиана повторного запуска по десяти замерам составила 702,41 мс у 8.14.0 и 698,83 мс у 8.14.1. На небольшие различия могла повлиять нагрузка на компьютер. Обе версии нашли MobiCom_mn 73.0 и показали одни и те же 13 различий в 31 поле для выбранной пары.

<details>
<summary>Как менялись результаты при смене порядка запуска</summary>

Стрелки показывают порядок запусков. В обеих колонках за основу взята 8.14.0. Минус означает, что в 8.14.1 операция заняла меньше времени.

| Проверяемая операция | 8.14.0 → 8.14.1 | 8.14.1 → 8.14.0 |
|---|---:|---:|
| Запуск в новой папке | -6,75% | +8,83% |
| Повторный запуск | -0,55% | -1,32% |
| Открытие каталога | -13,09% | -5,53% |
| Поиск MobiCom_mn | -4,33% | +1,99% |
| Сброс поиска | -0,83% | +13,38% |
| Открытие сравнения | +3,90% | +6,30% |
| Кеш iPhone 17 Pro · iOS 27.2.1 (24B156) | -0,16% | +1,80% |
| Кеш iPhone 17 Pro · iOS 27.3 (24C69) | +1,51% | +1,42% |
| Кеш iPad Pro 11″ (M5) · iPadOS 27.3 (24C69) | -0,37% | -0,27% |

</details>

| При повторном запуске · по 10 замеров | 8.14.0 | 8.14.1 |
|---|---:|---:|
| Частная память, МиБ | 225,98 [225,28–227,07], p95 227,07 | 226,83 [225,61–227,80], p95 227,80 |
| Рабочий набор, МиБ | 319,27 [318,61–324,46], p95 324,46 | 324,24 [323,50–325,04], p95 325,04 |
| Максимальный отклик после первого ответа, мс | 160,07 [155,16–163,75], p95 163,75 | 159,92 [154,34–163,84], p95 163,84 |
| Загрузка процессора, % | 2,94 [2,76–3,23], p95 3,23 | 3,06 [2,82–3,13], p95 3,13 |

Средняя загрузка процессора с учётом времени повторных запусков составила 2,98% у 8.14.0 и 3,02% у 8.14.1. Размер портативного ZIP вырос на 64 923 байт, с 93 116 229 до 93 181 152 байт.

## Предыдущие выпуски

Режимы Windows 10 с номерами сборок 19044 и 19045 проверяли на Windows 11. Проверку переключения интерфейса нельзя считать проверкой USB на Windows 10.

- [8.14.0 · история SIM, перенос данных и длительные запуски](https://github.com/Joska123d/CarrierPrism/blob/v8.14.0/docs/portable/VERIFICATION.md)
- [8.13.1 · возврат к штатным настройкам и ограничения iPad](https://github.com/Joska123d/CarrierPrism/blob/v8.13.1/docs/portable/VERIFICATION.md)
- [Архив результатов · в том числе проверка режимов Windows 10](https://github.com/Joska123d/CarrierPrism/blob/v8.14.0/docs/portable/VERIFICATION.md#предыдущие-выпуски)

<a id="english"></a>

## English

- Both builds yielded the same executable and ZIP, including all 163 entries and their metadata. Each build passed 906 baseline tests. A separate run including Apple data samples passed all 912 tests. These totals overlap.
- All 392 Windows modes passed, including ten online checks and an extended run. We also tested 24 upgrade paths, including both previews. The previous application files were recovered after four deliberately interrupted replacements in test folders.
- The portable executable kept a window open for 8 hours with 5,735 measurements. We also checked cache reads for 6 hours and UI navigation for 2 hours, with 29,128 page changes in the UI test. We checked data consistency and worker shutdown at the end of each run.
- In the guide we tested the order of three profiles, canceling a selection and the VoWiFi filter. We checked that Downloads and Guide keep the Apple catalog and the included profiles separate during a search. In both languages we checked the wizard’s full note and compared values for 34 settings across three profiles in the copied text and table. The English table used distinct letters for the MMS centre addresses. [Examples in Russian](Operators.md#pickthree)

The tests covered two simulated SIM lines, reordered lines, missing fields, profile version formatting, archive integrity, concurrent history updates and the offline FAQ. A separate set of 100,000 automated scenarios across ten areas was replayed against the final source. Replays were not counted as new scenarios. The cases included synthetic failures and do not estimate how often a problem occurs on real devices.

[FAQ](FAQ.en.md) · [Full window](screens8141/FaqEN.png) · [Compact window](screens8141/FaqSmallEN.png) · [SIM history](screens8141/SnapshotHistoryEN.png)

**Moving the portable folder.** All five launches using standard and extended paths on one volume succeeded without administrator rights. Settings were preserved. In a separate test, Windows read the files via a volume GUID path but rejected the launch with error 87. Open the folder using its drive letter in File Explorer and start `CarrierPrism.exe`. We did not test a different physical drive.

**Limits.** Tests ran on Windows 11 x64. Windows 10 was not separately exercised in this run. No physical iPhone or iPad was modified. Phone and carrier service depend on the network and account. A stock profile name cannot establish that an earlier AirLift rule has been removed. See [Recovery](Recovery.md#english).

### Performance compared with 8.14.0

Two runs in opposite order on one PC produced 212 observations per version after warm-ups. Each cell shows the median, [minimum–maximum] and 95th percentile. The change column compares the medians. Times are in milliseconds. Launch and cache checks used the actual executable from each ZIP. Four UI tasks used matching WPF test builds and the same fixtures. The Windows file cache was not cleared.

| Action | Runs per version | 8.14.0 | 8.14.1 | Change |
|---|---:|---:|---:|---:|
| Launch in a new folder | 10 | 3100.64 [2665.26–3246.09], p95 3246.09 | 2954.03 [2600.85–4710.00], p95 4710.00 | -4.7% |
| Repeat launch | 10 | 702.41 [670.43–769.28], p95 769.28 | 698.83 [684.38–713.24], p95 713.24 | -0.5% |
| Open catalog | 30 | 24.37 [19.67–52.10], p95 50.96 | 22.44 [19.51–53.68], p95 52.65 | -7.9% |
| Search for MobiCom_mn | 30 | 8.62 [5.94–16.74], p95 13.02 | 8.51 [6.35–21.67], p95 20.97 | -1.3% |
| Clear search | 30 | 21.29 [16.56–65.83], p95 58.65 | 23.03 [18.30–64.60], p95 54.63 | +8.2% |
| Open comparison | 30 | 19.10 [14.12–34.25], p95 34.06 | 20.03 [15.71–48.34], p95 36.70 | +4.9% |
| Cached iPhone 17 Pro · iOS 27.2.1 (24B156) | 24 | 100.22 [96.91–122.77], p95 119.06 | 101.31 [96.58–105.75], p95 103.61 | +1.1% |
| Cached iPhone 17 Pro · iOS 27.3 (24C69) | 24 | 127.50 [122.11–132.31], p95 131.34 | 129.93 [126.03–144.70], p95 142.09 | +1.9% |
| Cached iPad Pro 11″ (M5) · iPadOS 27.3 (24C69) | 24 | 28.45 [26.28–29.42], p95 29.29 | 28.37 [27.32–30.37], p95 30.29 | -0.3% |

Of nine tasks, 3 had a lower median time in both runs and 2 had a higher one in both. The other results varied between runs or included a tie. The median time to reopen the app across all ten trials was 702.41 ms with 8.14.0 and 698.83 ms with 8.14.1. System load can affect small differences. Both versions found MobiCom_mn 73.0 and reported the same 13 differences across the 31 fields of the test pair.

<details>
<summary>Changes by run</summary>

The arrows show which version ran first. Both columns give the change in median time for 8.14.1 relative to 8.14.0. A minus sign means the task took less time.

| Task | 8.14.0 → 8.14.1 | 8.14.1 → 8.14.0 |
|---|---:|---:|
| Launch in a new folder | -6.75% | +8.83% |
| Repeat launch | -0.55% | -1.32% |
| Open catalog | -13.09% | -5.53% |
| Search for MobiCom_mn | -4.33% | +1.99% |
| Clear search | -0.83% | +13.38% |
| Open comparison | +3.90% | +6.30% |
| Cached iPhone 17 Pro · iOS 27.2.1 (24B156) | -0.16% | +1.80% |
| Cached iPhone 17 Pro · iOS 27.3 (24C69) | +1.51% | +1.42% |
| Cached iPad Pro 11″ (M5) · iPadOS 27.3 (24C69) | -0.37% | -0.27% |

</details>

| Metric after a repeat launch | 8.14.0 | 8.14.1 |
|---|---:|---:|
| Private memory, MiB | 225.98 [225.28–227.07], p95 227.07 | 226.83 [225.61–227.80], p95 227.80 |
| Working set, MiB | 319.27 [318.61–324.46], p95 324.46 | 324.24 [323.50–325.04], p95 325.04 |
| Longest response after the first reply, ms | 160.07 [155.16–163.75], p95 163.75 | 159.92 [154.34–163.84], p95 163.84 |
| CPU usage, % | 2.94 [2.76–3.23], p95 3.23 | 3.06 [2.82–3.13], p95 3.13 |

Time-weighted CPU usage during repeat launches was 2.98% for 8.14.0 and 3.02% for 8.14.1. The portable ZIP size increased by 64,923 bytes, from 93,116,229 to 93,181,152 bytes.
