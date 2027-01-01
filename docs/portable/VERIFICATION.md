# Проверка CarrierPrism 8.14.2

[English](#english) · [Как собрать](../../windows/BUILD.md) · [Тесты](../../windows/qa) · [Контрольные суммы](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.2/SHA256SUMS.txt)

На Windows 11 x64 проверили портативный комплект, переход с прежних версий и работу новой справки. Для сценариев связи использовали модель устройства. На настоящий iPhone или iPad профили не записывали.

[FAQ](FAQ.md) · [Обратная связь](screens8142/Feedback.png) · [Обычное окно](screens8142/Faq.png) · [Узкое окно](screens8142/FaqSmall.png) · [История SIM](screens8142/SnapshotHistory.png) · [Файлы возврата](screens8142/SnapshotFiles.png)

### Что проверили

| Область | Результат |
|---|---|
| Сборка | Две чистые сборки из публикуемых исходников дали одинаковые EXE и ZIP. В архиве программы 163 файла. В отдельном архиве исходников и тестов 713 файлов. |
| Справка | 34 ответа на каждом языке. Поиск без интернета, переключение вкладок, узкое окно и клавиатура. На вкладке «Обратная связь» можно проверить сводку до копирования. Программа не отправляет её автоматически. |
| SIM и история | Восемь проверок с двумя виртуальными линиями t2 и МегаФона на iPhone 17 Pro, iOS 27.2.1 (24B156) и iOS 27.3 (24C69). При отсутствии версии одного имени недостаточно для отметки «Активен». В трёх сценариях неполного сохранения квитанции предупреждение отделено от результата повторного чтения. Повторной отправки команды не было. |
| Программа и интерфейс | 906 основных тестов и 6 дополнительных на происхождение профилей. Для окна и связанных сценариев пройдены 329 экранных проверок, 30 автономных, 16 проверок времени, 10 сетевых, 6 с имитацией устройства и длительный прогон навигации. Отдельно проверены 14 сценариев ядра и 40 окон на другом стенде. У StartCheck 242 проверки. |
| Обновление | 23 комплекта, включая обе редакции 8.6.1, и две Windows Preview. В каждом случае семь раз чередовали старую и новую программу. Содержимое контрольных снимков и точек возврата сохранилось. |
| Перенос | Пять запусков из разных папок без прав администратора на том же томе. Чтение по системному пути с GUID тома получилось. Запуск по такому пути Windows отклонила с кодом 87. Для запуска используйте обычный путь с буквой диска. Физически другой диск не проверялся. |

GitHub временно ограничил запрос к списку выпусков. После восстановления квоты повторили только его. Приняты все десять сетевых сценариев. В первом опыте с окном стенд отклонил длительность 6 000 секунд до открытия программы. После исправления параметров стенда заново провели именно этот опыт. В таблицу попали только завершившиеся прогоны.

### Длительная работа

| Режим | Секунды | Отсчёты | Частная память, МиБ | Рабочий набор, МиБ | Дескрипторы | Потоки |
| --- | --- | --- | --- | --- | --- | --- |
| Окно из ZIP | 6000,0 | 1194 | 181,6–243,9 | 267,7–382,6 | 983–1305 | 37–55 |
| Чтение кеша | 6000,0 | 1472 | 93,7–98,9 | 160,0–165,1 | 568–577 | 5–12 |
| Навигация WPF | 7202,4 | 2627 | 133,5–267,0 | 213,5–380,0 | 648–676 | 16–24 |

Для окна и кеша указано число проверок, для WPF — число снимков состояния. За 2625 проходов интерфейса открыто страниц — 28875, меню — 5250, окон — 656. Диапазоны показывают минимум и максимум внутри каждого процесса. Прогоны шли параллельно, их длительности не складываются. Контрольные файлы кеша сохранились. После закрытия не осталось рабочих процессов.

## Скорость по сравнению с 8.14.1

**Первый запуск в отдельной папке** −1,02%. В обратном порядке знак изменения поменялся. **Открытие каталога** +3,99%. В обоих порядках медиана выше. Для первого запуска p95 изменился на −8,70%. При десяти запусках на версию этот показатель по ближайшему рангу совпадает с самым долгим запуском. По одному такому значению нельзя судить об устойчивой разнице в скорости.

Один ПК с Windows 11, Intel Core i7-13620H, логических процессоров — 16. Версии запускали в порядке A → B, затем B → A. В расчёт вошло по 212 измерений каждой версии. Размер ZIP в байтах — 93 181 152 → 93 196 398 (+15246).

**Время в миллисекундах. В ячейках указаны медиана · p95 (минимум–максимум).** Число повторов приведено для каждой версии. Минус означает, что действие заняло меньше времени.

| Действие | Повторов | A · 8.14.1 | B · 8.14.2 | Изменение медианы |
| --- | --- | --- | --- | --- |
| Первый запуск в отдельной папке | 10 | 3086,28 · 4261,52 (2691,58–4261,52) | 3054,89 · 3890,94 (2693,77–3890,94) | −1,02% |
| Повторный запуск | 10 | 708,04 · 821,45 (680,80–821,45) | 705,60 · 750,48 (682,97–750,48) | −0,34% |
| Открытие каталога | 30 | 23,05 · 52,48 (20,06–53,26) | 23,97 · 54,08 (19,98–54,52) | +3,99% |
| Поиск MobiCom_mn | 30 | 8,55 · 21,96 (6,36–35,18) | 8,93 · 20,36 (6,34–23,85) | +4,41% |
| Сброс поиска | 30 | 26,01 · 60,02 (18,80–70,74) | 26,81 · 57,58 (17,67–65,27) | +3,08% |
| Сравнение | 30 | 20,30 · 43,15 (15,68–48,31) | 21,25 · 34,71 (15,84–43,86) | +4,65% |
| Кеш iPhone 17 Pro · iOS 27.2.1 (24B156) | 24 | 98,64 · 103,51 (96,15–105,32) | 98,70 · 104,11 (94,80–107,98) | +0,06% |
| Кеш iPhone 17 Pro · iOS 27.3 (24C69) | 24 | 127,19 · 145,03 (121,34–145,50) | 127,60 · 140,85 (122,46–144,49) | +0,32% |
| Кеш iPad Pro M5 · iPadOS 27.3 (24C69) | 24 | 28,10 · 29,60 (27,24–29,95) | 27,44 · 29,15 (26,54–29,20) | −2,32% |

<details>
<summary><b>Влияние порядка, память и нагрузка на процессор</b></summary>

В обоих столбцах показано изменение времени версии B относительно A. Итог рассчитан по всем учтённым наблюдениям.

| Действие | A → B | B → A | Вместе |
| --- | --- | --- | --- |
| Первый запуск в отдельной папке | +8,95% | −6,96% | −1,02% |
| Повторный запуск | +0,57% | −0,50% | −0,34% |
| Открытие каталога | +2,92% | +5,11% | +3,99% |
| Поиск MobiCom_mn | +7,04% | +1,76% | +4,41% |
| Сброс поиска | −3,98% | +11,03% | +3,08% |
| Сравнение | −14,25% | +10,29% | +4,65% |
| Кеш iPhone 17 Pro · iOS 27.2.1 (24B156) | −0,01% | −1,41% | +0,06% |
| Кеш iPhone 17 Pro · iOS 27.3 (24C69) | −0,29% | +0,50% | +0,32% |
| Кеш iPad Pro M5 · iPadOS 27.3 (24C69) | −3,53% | −2,15% | −2,32% |

**Первый запуск в отдельной папке.** Нагрузка на ЦП рассчитана за время наблюдения с учётом процессов программы и количества логических процессоров.

| Показатель | 8.14.1 | 8.14.2 |
| --- | --- | --- |
| Приватная память, МиБ | 233,45 · 247,64 (206,61–247,64) | 234,94 · 248,29 (230,94–248,29) |
| Рабочий набор, МиБ | 366,96 · 385,37 (332,20–385,37) | 368,99 · 384,78 (363,57–384,78) |
| Время ЦП, мс | 1914,06 · 2953,12 (1640,62–2953,12) | 2109,38 · 2796,88 (1937,50–2796,88) |
| Нагрузка на ЦП, % | 2,46 · 3,51 (1,95–3,51) | 2,66 · 3,26 (2,24–3,26) |
| Отклик окна, мс | 0,14 · 0,16 (0,11–0,16) | 0,13 · 0,20 (0,10–0,20) |
| Дескрипторы | 1301,0 · 1305,0 (1266,0–1305,0) | 1301,5 · 1305,0 (1301,0–1305,0) |
| Потоки | 55,0 · 55,0 (54,0–55,0) | 55,0 · 56,0 (55,0–56,0) |

CPU — процессорное время в миллисекундах. RAM — приватная память в МиБ. Для действий в окне использовались диагностические сборки WPF. Запуск и чтение кеша измеряли в EXE из ZIP.

| Действие | A · CPU | B · CPU | A · RAM | B · RAM |
| --- | --- | --- | --- | --- |
| Первый запуск в отдельной папке | 1914,1 · 2953,1 (1640,6–2953,1) | 2109,4 · 2796,9 (1937,5–2796,9) | 233,5 · 247,6 (206,6–247,6) | 234,9 · 248,3 (230,9–248,3) |
| Повторный запуск | 1312,5 · 1500,0 (1250,0–1500,0) | 1343,8 · 1453,1 (1187,5–1453,1) | 226,5 · 230,4 (225,9–230,4) | 226,8 · 230,8 (226,1–230,8) |
| Открытие каталога | 15,6 · 62,5 (0,0–62,5) | 23,4 · 62,5 (0,0–62,5) | 153,2 · 164,2 (139,3–166,0) | 153,5 · 166,5 (142,6–169,1) |
| Поиск MobiCom_mn | 15,6 · 31,2 (0,0–62,5) | 15,6 · 31,2 (0,0–31,2) | 154,2 · 164,2 (139,3–166,0) | 153,5 · 166,5 (142,6–169,1) |
| Сброс поиска | 31,2 · 62,5 (15,6–78,1) | 31,2 · 78,1 (15,6–109,4) | 155,6 · 165,8 (136,8–168,2) | 155,1 · 168,5 (138,0–171,1) |
| Сравнение | 31,2 · 78,1 (15,6–78,1) | 31,2 · 46,9 (15,6–62,5) | 155,0 · 166,2 (140,0–169,3) | 155,1 · 169,1 (141,8–172,5) |
| Кеш iPhone 17 Pro · iOS 27.2.1 (24B156) | 93,8 · 109,4 (78,1–109,4) | 93,8 · 109,4 (93,8–109,4) | 98,3 · 98,8 (96,4–98,8) | 97,2 · 98,3 (96,3–98,3) |
| Кеш iPhone 17 Pro · iOS 27.3 (24C69) | 125,0 · 140,6 (109,4–156,2) | 125,0 · 140,6 (125,0–140,6) | 98,3 · 98,9 (96,6–98,9) | 97,3 · 98,1 (96,3–98,2) |
| Кеш iPad Pro M5 · iPadOS 27.3 (24C69) | 31,2 · 31,2 (15,6–31,2) | 31,2 · 31,2 (15,6–31,2) | 98,3 · 98,8 (98,2–98,8) | 97,9 · 98,4 (97,1–98,5) |

Отклик окна и задержка очереди WPF в миллисекундах характеризуют разные события. Сравнивать их стоит в пределах одной строки.

| Действие | 8.14.1 | 8.14.2 |
| --- | --- | --- |
| Первый запуск в отдельной папке | 0,140 · 0,160 (0,105–0,160) | 0,132 · 0,203 (0,096–0,203) |
| Повторный запуск | 0,153 · 0,216 (0,087–0,216) | 0,163 · 0,241 (0,101–0,241) |
| Открытие каталога | 2,574 · 4,635 (1,916–5,132) | 2,839 · 4,646 (1,872–6,057) |
| Поиск MobiCom_mn | 8,376 · 21,774 (6,190–34,805) | 8,679 · 20,060 (6,172–23,581) |
| Сброс поиска | 23,950 · 57,009 (16,907–66,348) | 23,035 · 54,285 (16,086–60,482) |
| Сравнение | 19,477 · 41,870 (14,932–46,613) | 20,400 · 33,544 (15,012–42,368) |

</details>

**Одна незавершённая серия.** В 8.14.1 отдельный процесс сообщил об ошибке доступа перед проверкой кеша. Причину установить не удалось. Десять успешных замеров запуска сохранили, серию повторили целиком. Выше приведены четыре полные серии. Если взять первые десять замеров каждого типа запуска, медиана в новой папке составит 2911,11 мс для 8.14.1 и 3054,89 мс для 8.14.2 (+4,94%). Для повторного запуска разница составит +1,62%. Знак меняется в зависимости от выборки, поэтому делать вывод об ускорении запуска рано.

В каждой полной серии первый и повторный запуск измеряли по пять раз. Отсчёт начинали непосредственно перед созданием процесса и завершали при первом ответе видимого окна. Это время не показывает, когда можно начать операцию по USB, и не моделирует запуск после перезагрузки Windows.

Для каждого из четырёх действий WPF исключали две прогревочные пробы в серии, для каждого из трёх чтений кеша — одну. Всего исключили по 22 пробы на версию. Такое же правило применялось в предыдущем сравнении 8.14.1 с 8.14.0.

Обе программы в этом сравнении показывали 679 записей Apple по умолчанию. Два комплектных пакета учитывались отдельно. Перед сравнением времени сверили данные и результаты действий. Цифры относятся к этому ПК и не позволяют предсказать скорость на Pentium P6100.

### Сверка с Cross 8.14.1

В 19 общих каталогах сравнили 12 183 строки. Совпали исходные значения, русские подписи и происхождение 377 673 полей. Среди английских надписей есть 17 различий в названии билайна для Wi-Fi Calling. Это разница в отображении бренда, значения параметров совпали. Совпали 545 результатов сравнения и 323 результата поиска. Экспорт одного и того же примера отличался только временем создания.

**Границы проверки.** Каталог показывает параметры профиля. Регистрация в сети, вызовы, SMS, 5G и режим модема зависят и от оператора. На iPad сначала проверьте штатные настройки. Значок 5G сам по себе не подтверждает передачу данных по NR. Универсальное снятие старых привязок AirLift не подтверждено. В этом прогоне не было физического устройства Apple, Windows 10, ноутбука с Pentium P6100 или второй физической системы хранения.

## Предыдущие выпуски

- [8.14.1 · каталоги по сборкам, условия замеров и длительные запуски](https://github.com/Joska123d/CarrierPrism/blob/v8.14.1/docs/portable/VERIFICATION.md)
- [8.14.0 · история SIM и сравнение выпусков](https://github.com/Joska123d/CarrierPrism/blob/v8.14.0/docs/portable/VERIFICATION.md)
- [8.13.1 · диагностика привязок и история CarrierSIM](https://github.com/Joska123d/CarrierPrism/blob/v8.13.1/docs/portable/VERIFICATION.md)

**Уточнение к сравнению 8.14.1 с 8.14.0.** Измерения запуска включали все десять проб. Для действий в окне и чтения кеша первые пробы в каждой серии исключались. Медиана первого запуска снизилась на 4,7%, но в одном порядке версия 8.14.1 была быстрее на 6,75%, а в обратном медленнее на 8,83%. При десяти запусках p95 равен максимуму, поэтому рост с 3246 до 4710 мс не доказывает устойчивой задержки. Результат открытия каталога также зависит от состава списка. При одном и том же наборе из 679 записей Apple в старом интерфейсе дополнительно сразу показывались два комплектных пакета.

<a id="english"></a>

## English

[Build](../../windows/BUILD.md) · [Tests](../../windows/qa) · [Checksums](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.2/SHA256SUMS.txt)

We tested the portable Windows x64 package on Windows 11, including upgrades and the new help pages. Device actions ran against simulated lines. No profile was written to a real iPhone or iPad.

[FAQ](FAQ.en.md) · [Feedback](screens8142/FeedbackEN.png) · [Full window](screens8142/FaqEN.png) · [Compact window](screens8142/FaqSmallEN.png) · [SIM history](screens8142/SnapshotHistoryEN.png)

### Coverage

| Area | Result |
|---|---|
| Build | Two clean builds from the distributed source produced identical executables and portable ZIP files. The app archive has 163 files. The source and test archive contains 713 files. |
| Help | 34 answers in each language, offline search, tabs, narrow layout and keyboard navigation. Feedback shows a preview before copying. The app never submits it automatically. |
| SIM and history | Eight checks on a virtual iPhone 17 Pro with t2 and MegaFon, iOS 27.2.1 (24B156) and iOS 27.3 (24C69). Matching a name alone no longer marks a profile as active when the version is missing. In three incomplete receipt scenarios, the local warning stayed separate from the independent device readback. The app did not resend a write. |
| App and interface | 906 main tests and 6 additional profile origin tests. The desktop suite covered 329 screen cases, 30 offline, 16 timing, 10 network, 6 simulations and a navigation endurance run. A separate harness covered 14 core cases and 40 windows. StartCheck passed 242 checks. |
| Upgrade | 23 packages including both 8.6.1 revisions and two Windows previews. Each used seven alternating launches of the previous and current apps. The reference snapshots and recovery records were preserved. |
| Portability | Five launches from separate folders without elevation on the same volume. Reading via a volume GUID path worked. Windows rejected launching via that path with error 87. Use a standard path with a drive letter. A separate physical drive was unavailable. |

GitHub temporarily rate-limited the release check. We repeated only that case after the reset. All ten network cases passed. The first window run stopped in the harness before it launched the application because it did not accept a 6,000-second interval. We corrected the harness and repeated that run. Only completed trials appear below.

### Endurance

| Test | Seconds | Samples | Private, MiB | Working set, MiB | Handles | Threads |
| --- | --- | --- | --- | --- | --- | --- |
| Release window | 6000.0 | 1194 | 181.6–243.9 | 267.7–382.6 | 983–1305 | 37–55 |
| Read-only cache | 6000.0 | 1472 | 93.7–98.9 | 160.0–165.1 | 568–577 | 5–12 |
| WPF navigation | 7202.4 | 2627 | 133.5–267.0 | 213.5–380.0 | 648–676 | 16–24 |

Samples count checks in the first two rows and recorded snapshots in the third. The WPF run completed 2625 rounds, visiting 28875 pages, 5250 menus and 656 windows. Ranges are minima and maxima within each process. Trials ran concurrently. Cache reference files remained unchanged and no worker processes were left running.

### Performance against 8.14.1

**First run in a fresh folder** -1.02%. The direction changed with run order. **Open catalog** +3.99%. Both orders produced a higher median. First-start p95 changed by -8.70%. With ten starts per version our nearest-rank p95 is the slowest observed run. It does not establish a general slowdown or speedup.

Same Windows 11 PC, Intel Core i7-13620H, 16 logical processors. We ran A → B and B → A. Each version contributed 212 timed samples. The EXE was extracted from the published or candidate ZIP. Size in bytes — 93 181 152 → 93 196 398 (+15246).

**Milliseconds. Each cell gives median · p95 (minimum–maximum).** The count applies to each version. A negative change means less time.

| Action | Runs each | A · 8.14.1 | B · 8.14.2 | Median Δ |
| --- | --- | --- | --- | --- |
| First run in a fresh folder | 10 | 3086.28 · 4261.52 (2691.58–4261.52) | 3054.89 · 3890.94 (2693.77–3890.94) | -1.02% |
| Repeat start | 10 | 708.04 · 821.45 (680.80–821.45) | 705.60 · 750.48 (682.97–750.48) | -0.34% |
| Open catalog | 30 | 23.05 · 52.48 (20.06–53.26) | 23.97 · 54.08 (19.98–54.52) | +3.99% |
| Search for MobiCom_mn | 30 | 8.55 · 21.96 (6.36–35.18) | 8.93 · 20.36 (6.34–23.85) | +4.41% |
| Clear search | 30 | 26.01 · 60.02 (18.80–70.74) | 26.81 · 57.58 (17.67–65.27) | +3.08% |
| Compare | 30 | 20.30 · 43.15 (15.68–48.31) | 21.25 · 34.71 (15.84–43.86) | +4.65% |
| Cache · iPhone 17 Pro · iOS 27.2.1 (24B156) | 24 | 98.64 · 103.51 (96.15–105.32) | 98.70 · 104.11 (94.80–107.98) | +0.06% |
| Cache · iPhone 17 Pro · iOS 27.3 (24C69) | 24 | 127.19 · 145.03 (121.34–145.50) | 127.60 · 140.85 (122.46–144.49) | +0.32% |
| Cache · iPad Pro M5 · iPadOS 27.3 (24C69) | 24 | 28.10 · 29.60 (27.24–29.95) | 27.44 · 29.15 (26.54–29.20) | -2.32% |

<details>
<summary><b>Order effects, CPU use and memory</b></summary>

The changes below compare B with A within each run order. The combined figures use all included samples, without averaging the two percentages.

| Action | A → B | B → A | Combined |
| --- | --- | --- | --- |
| First run in a fresh folder | +8.95% | -6.96% | -1.02% |
| Repeat start | +0.57% | -0.50% | -0.34% |
| Open catalog | +2.92% | +5.11% | +3.99% |
| Search for MobiCom_mn | +7.04% | +1.76% | +4.41% |
| Clear search | -3.98% | +11.03% | +3.08% |
| Compare | -14.25% | +10.29% | +4.65% |
| Cache · iPhone 17 Pro · iOS 27.2.1 (24B156) | -0.01% | -1.41% | +0.06% |
| Cache · iPhone 17 Pro · iOS 27.3 (24C69) | -0.29% | +0.50% | +0.32% |
| Cache · iPad Pro M5 · iPadOS 27.3 (24C69) | -3.53% | -2.15% | -2.32% |

**First start in a fresh directory.** CPU percentage includes the observed processes and is normalized over the logical processors during the measured interval.

| Metric | 8.14.1 | 8.14.2 |
| --- | --- | --- |
| Private memory, MiB | 233.45 · 247.64 (206.61–247.64) | 234.94 · 248.29 (230.94–248.29) |
| Working set, MiB | 366.96 · 385.37 (332.20–385.37) | 368.99 · 384.78 (363.57–384.78) |
| CPU time, ms | 1914.06 · 2953.12 (1640.62–2953.12) | 2109.38 · 2796.88 (1937.50–2796.88) |
| CPU, % | 2.46 · 3.51 (1.95–3.51) | 2.66 · 3.26 (2.24–3.26) |
| Window response, ms | 0.14 · 0.16 (0.11–0.16) | 0.13 · 0.20 (0.10–0.20) |
| Handles | 1301.0 · 1305.0 (1266.0–1305.0) | 1301.5 · 1305.0 (1301.0–1305.0) |
| Threads | 55.0 · 55.0 (54.0–55.0) | 55.0 · 56.0 (55.0–56.0) |

CPU is processor time in ms. RAM is private memory in MiB. The WPF operations use diagnostic builds. The cache and startup measurements use the actual EXE.

| Action | A · CPU | B · CPU | A · RAM | B · RAM |
| --- | --- | --- | --- | --- |
| First run in a fresh folder | 1914.1 · 2953.1 (1640.6–2953.1) | 2109.4 · 2796.9 (1937.5–2796.9) | 233.5 · 247.6 (206.6–247.6) | 234.9 · 248.3 (230.9–248.3) |
| Repeat start | 1312.5 · 1500.0 (1250.0–1500.0) | 1343.8 · 1453.1 (1187.5–1453.1) | 226.5 · 230.4 (225.9–230.4) | 226.8 · 230.8 (226.1–230.8) |
| Open catalog | 15.6 · 62.5 (0.0–62.5) | 23.4 · 62.5 (0.0–62.5) | 153.2 · 164.2 (139.3–166.0) | 153.5 · 166.5 (142.6–169.1) |
| Search for MobiCom_mn | 15.6 · 31.2 (0.0–62.5) | 15.6 · 31.2 (0.0–31.2) | 154.2 · 164.2 (139.3–166.0) | 153.5 · 166.5 (142.6–169.1) |
| Clear search | 31.2 · 62.5 (15.6–78.1) | 31.2 · 78.1 (15.6–109.4) | 155.6 · 165.8 (136.8–168.2) | 155.1 · 168.5 (138.0–171.1) |
| Compare | 31.2 · 78.1 (15.6–78.1) | 31.2 · 46.9 (15.6–62.5) | 155.0 · 166.2 (140.0–169.3) | 155.1 · 169.1 (141.8–172.5) |
| Cache · iPhone 17 Pro · iOS 27.2.1 (24B156) | 93.8 · 109.4 (78.1–109.4) | 93.8 · 109.4 (93.8–109.4) | 98.3 · 98.8 (96.4–98.8) | 97.2 · 98.3 (96.3–98.3) |
| Cache · iPhone 17 Pro · iOS 27.3 (24C69) | 125.0 · 140.6 (109.4–156.2) | 125.0 · 140.6 (125.0–140.6) | 98.3 · 98.9 (96.6–98.9) | 97.3 · 98.1 (96.3–98.2) |
| Cache · iPad Pro M5 · iPadOS 27.3 (24C69) | 31.2 · 31.2 (15.6–31.2) | 31.2 · 31.2 (15.6–31.2) | 98.3 · 98.8 (98.2–98.8) | 97.9 · 98.4 (97.1–98.5) |

Window response and WPF dispatcher delay in ms have different meanings. Compare each row with its counterpart.

| Action | 8.14.1 | 8.14.2 |
| --- | --- | --- |
| First run in a fresh folder | 0.140 · 0.160 (0.105–0.160) | 0.132 · 0.203 (0.096–0.203) |
| Repeat start | 0.153 · 0.216 (0.087–0.216) | 0.163 · 0.241 (0.101–0.241) |
| Open catalog | 2.574 · 4.635 (1.916–5.132) | 2.839 · 4.646 (1.872–6.057) |
| Search for MobiCom_mn | 8.376 · 21.774 (6.190–34.805) | 8.679 · 20.060 (6.172–23.581) |
| Clear search | 23.950 · 57.009 (16.907–66.348) | 23.035 · 54.285 (16.086–60.482) |
| Compare | 19.477 · 41.870 (14.932–46.613) | 20.400 · 33.544 (15.012–42.368) |

</details>

**One incomplete batch.** On 8.14.1 a separate process reported an access error before the cache check. We kept the ten successful start timings, repeated the entire batch and used the four complete batches above. The cause remains unknown. Using the first ten observations per type of start instead gives 2911.11 ms for a fresh 8.14.1 start and 3054.89 ms for 8.14.2 (+4.94%). Repeat starts differ by +1.62%. The direction depends on the sample, so we cannot claim faster startup.

Each complete batch contains five fresh and five repeat starts. We timed from just before process creation through the first response of the visible window. This does not measure readiness for a USB operation or a cold OS boot. For each of the four WPF actions we excluded two warm-up samples per batch, and for each of the three cache reads one per batch. That is 22 excluded observations per version. The same distinction applies to the older comparison of 8.14.1 and 8.14.0.

Both versions in this run displayed 679 Apple entries by default. Two bundled packages were counted separately. We matched the data and the operation results before comparing timings. This is a measurement on one PC, not an estimate for a Pentium P6100.

### Cross 8.14.1 comparison

We matched 12,183 rows across 19 shared catalogs. Raw values, Russian labels and origins agreed for all 377,673 fields. There were 17 English branding differences for Beeline Wi-Fi Calling, with identical values. All 545 comparison results and 323 searches agreed. The shared sample export differed only in creation time.

**Limits.** Profile settings cannot guarantee network registration, calls, SMS, 5G or tethering. Try the built-in settings first on iPad. A 5G icon alone does not confirm NR data traffic. Universal removal of legacy AirLift bindings remains unverified. This test did not cover physical Apple hardware, a real Windows 10 installation, a Pentium P6100 laptop or a second physical storage device.
