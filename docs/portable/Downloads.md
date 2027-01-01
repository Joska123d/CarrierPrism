# Скачать CarrierPrism для Windows x64

[На главную](../../README.md) · [Что изменилось](../../CHANGELOG.md) · [Совместимость](Compatibility.md) · [Инструкция](Windows.md) · [Обсуждение на 4PDA](https://4pda.to/forum/index.php?showtopic=1131653)

**Сравнение без USB** · [Cross для Linux x64, Linux ARM64 и Windows x64](https://github.com/Joska123d/CarrierPrism/releases/tag/cross-v8.14.1) · [Справочник в браузере](https://github.com/Joska123d/CarrierPrism/releases/download/cross-v8.14.1/CarrierPrism-Cross-8.14.1-Guide.zip) · [Проверенные системы](https://github.com/Joska123d/CarrierPrism/blob/cross-v8.14.1/CHECKS.md)

## Версия 8.14.2 · Windows x64

Для Windows 10 и 11 нужен процессор x64, совместимый с вашей версией Windows. В CarrierPrism уже есть .NET 10 и Python. С версии 8.10.0 встроенная .NET не требует SSE4.2. [Требования к компьютеру и список совместимых устройств](Compatibility.md)

| Файл | Загрузка | Когда нужен |
|---|---|---|
| **CarrierPrism** | **[Скачать с GitHub · Windows x64](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.2/CarrierPrism-8.14.2-Portable-Windows-x64.zip)** | Для первого запуска и обновления |
| Помощник запуска | [Скачать с GitHub · StartCheck](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.2/CarrierPrism-8.14.2-StartCheck-x64.zip) | Если окно программы не появляется |

[Как проверить запуск](Windows.md#если-окно-программы-не-открывается) · [Все файлы выпуска на GitHub](https://github.com/Joska123d/CarrierPrism/releases/tag/v8.14.2)

**Первый запуск.** Распакуйте ZIP целиком и запустите **CarrierPrism.exe**. Программа хранит данные в соседней папке **Data**. Подключать телефон для просмотра гида и загрузки пакетов не нужно.

**Обновление.** Закройте приложение, сделайте копию рабочей папки и замените только **CarrierPrism.exe** и **README.txt**. Свою **Data** оставьте на месте. [Подробности обновления и возврата](Windows.md#обновление-без-потери-данных)

**Проверка ZIP.** Сравните SHA-256 с записью для этого файла в SHA256SUMS.txt того же выпуска. В 8.14.2 также можно распознать без интернета 22 прежних архива программы от 8.3.0 до 8.14.1.

Если сумма отличается, не запускайте программу. У EXE нет цифровой подписи издателя.

[Скачать с GitHub · SHA256SUMS.txt](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.2/SHA256SUMS.txt) · [Проверка в PowerShell](Windows.md#проверка-архива-и-запуск)

[Частые вопросы (FAQ)](FAQ.md) · [Язык и уведомления](Windows.md#app-updates) · [Как пользоваться автономным режимом с USB](Windows.md#network) · [Что изменилось](../../CHANGELOG.md) · [Проверки и ограничения](VERIFICATION.md)

### Дополнительные файлы

- [Скачать с GitHub · справка по 65 вариантам устройств](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.2/CarrierPrism-8.14.2-Compatibility.html) · [Скачать с GitHub · гид по профилям iPhone и iPad](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.2/CarrierPrism-8.14.2-Guide.html). Обе страницы работают в браузере без интернета. В гиде для браузера 41 каталог. Для поиска по всему архиву из 751 каталога откройте [гид в программе для Windows](Windows.md#как-найти-настройку-в-архиве).
- [Скачать с GitHub · исходники и тесты](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.2/CarrierPrism-8.14.2-source-and-tests.zip)

## Предыдущие версии

У каждого ZIP в [первом сообщении на 4PDA](https://4pda.to/forum/index.php?showtopic=1131653#entry146515540) есть свой счётчик скачиваний. Прямые ссылки с именами ZIP ведут на те же вложения. GitHub считает свои скачивания отдельно. В **8.6.1 r2** обновлён только README. До 8.4.2 включительно эта ветка выходила под именем CarrierSelector.

| Версия | GitHub | 4PDA | Основное изменение |
|---|---|---|---|
| **8.14.1** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.1/CarrierPrism-8.14.1-Portable-Windows-x64.zip) | [CarrierPrism-8.14.1-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36902865/CarrierPrism-8.14.1-Portable-Windows-x64.zip) (88.86 МБ) | Сверка истории SIM, три профиля рядом и справка без интернета. [Результаты](https://github.com/Joska123d/CarrierPrism/blob/v8.14.1/docs/portable/VERIFICATION.md) |
| 8.14.1 · помощник | [Скачать с GitHub · StartCheck](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.1/CarrierPrism-8.14.1-StartCheck-x64.zip) | [CarrierPrism-8.14.1-StartCheck-x64.zip](https://4pda.to/forum/dl/post/36902854/CarrierPrism-8.14.1-StartCheck-x64.zip) (106.0 КБ) | Диагностика запуска Windows |
| **8.14.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.0/CarrierPrism-8.14.0-Portable-Windows-x64.zip) | [CarrierPrism-8.14.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36888228/CarrierPrism-8.14.0-Portable-Windows-x64.zip) (88.80 МБ) | История SIM и сравнение профилей в разных выпусках ОС. [Результаты](https://github.com/Joska123d/CarrierPrism/blob/v8.14.0/docs/portable/VERIFICATION.md) |
| 8.14.0 · помощник | [Скачать с GitHub · StartCheck](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.0/CarrierPrism-8.14.0-StartCheck-x64.zip) | [CarrierPrism-8.14.0-StartCheck-x64.zip](https://4pda.to/forum/dl/post/36888221/CarrierPrism-8.14.0-StartCheck-x64.zip) (106.0 КБ) | Диагностика запуска Windows |
| **8.13.1** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.13.1/CarrierPrism-8.13.1-Portable-Windows-x64.zip) | [CarrierPrism-8.13.1-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36885714/CarrierPrism-8.13.1-Portable-Windows-x64.zip) (88.53 МБ) | Уточнены сброс IPCC, настройка RC и бета-версий и работа с iPad. [Результаты](https://github.com/Joska123d/CarrierPrism/blob/v8.13.1/docs/portable/VERIFICATION.md) |
| 8.13.1 · помощник | [Скачать с GitHub · StartCheck](https://github.com/Joska123d/CarrierPrism/releases/download/v8.13.1/CarrierPrism-8.13.1-StartCheck-x64.zip) | [CarrierPrism-8.13.1-StartCheck-x64.zip](https://4pda.to/forum/dl/post/36885707/CarrierPrism-8.13.1-StartCheck-x64.zip) (105.9 КБ) | Диагностика запуска Windows |
| **8.13.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.13.0/CarrierPrism-8.13.0-Portable-Windows-x64.zip) | [CarrierPrism-8.13.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36885515/CarrierPrism-8.13.0-Portable-Windows-x64.zip) (88.53 МБ) | Сверка привязок, история CarrierSIM, английский интерфейс, словарь и уведомления. [Результаты](https://github.com/Joska123d/CarrierPrism/blob/v8.13.0/docs/portable/VERIFICATION.md) |
| 8.13.0 · помощник | [Скачать с GitHub · StartCheck](https://github.com/Joska123d/CarrierPrism/releases/download/v8.13.0/CarrierPrism-8.13.0-StartCheck-x64.zip) | [CarrierPrism-8.13.0-StartCheck-x64.zip](https://4pda.to/forum/dl/post/36885514/CarrierPrism-8.13.0-StartCheck-x64.zip) (105.81 КБ) | Проверка запуска версии 8.13.0. |
| **8.12.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.12.0/CarrierPrism-8.12.0-Portable-Windows-x64.zip) | [CarrierPrism-8.12.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36882022/CarrierPrism-8.12.0-Portable-Windows-x64.zip) (88.25 МБ) | Автономный режим с USB и автоматическое восстановление доступа к сети. [Результаты](https://github.com/Joska123d/CarrierPrism/blob/v8.12.0/docs/portable/VERIFICATION.md) |
| 8.12.0 · помощник | [Скачать с GitHub · StartCheck](https://github.com/Joska123d/CarrierPrism/releases/download/v8.12.0/CarrierPrism-8.12.0-StartCheck-x64.zip) | [CarrierPrism-8.12.0-StartCheck-x64.zip](https://4pda.to/forum/dl/post/36884936/CarrierPrism-8.12.0-StartCheck-x64.zip) (105.61 КБ) | Проверка запуска версии 8.12.0. |
| **8.11.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.11.0/CarrierPrism-8.11.0-Portable-Windows-x64.zip) | [CarrierPrism-8.11.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36884996/CarrierPrism-8.11.0-Portable-Windows-x64.zip) (88.23 МБ) | Гид по 751 каталогу, несколько пожеланий для каждой SIM, проверка файлов возврата. [Результаты](https://github.com/Joska123d/CarrierPrism/blob/v8.11.0/docs/portable/VERIFICATION.md) |
| **8.10.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.10.0/CarrierPrism-8.10.0-Portable-Windows-x64.zip) | [CarrierPrism-8.10.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36884949/CarrierPrism-8.10.0-Portable-Windows-x64.zip) (86.43 МБ) | .NET 10 LTS без требования SSE4.2, удаление скачанного профиля с ПК, проверка результата сброса привязки. |
| 8.10.0 · помощник | [Скачать с GitHub · StartCheck](https://github.com/Joska123d/CarrierPrism/releases/download/v8.10.0/CarrierPrism-8.10.0-StartCheck-x64.zip) | [CarrierPrism-8.10.0-StartCheck-x64.zip](https://4pda.to/forum/dl/post/36884948/CarrierPrism-8.10.0-StartCheck-x64.zip) (103.06 КБ) | Проверка запуска версии 8.10.0. Для новой версии используйте помощник из того же выпуска. |
| **8.9.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.9.0/CarrierPrism-8.9.0-Portable-Windows-x64.zip) | [CarrierPrism-8.9.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36885001/CarrierPrism-8.9.0-Portable-Windows-x64.zip) (94.39 МБ) | Три профиля рядом, снимок до обновления, проверка обеих SIM и помощник запуска. |
| **8.8.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.8.0/CarrierPrism-8.8.0-Portable-Windows-x64.zip) | [CarrierPrism-8.8.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36884999/CarrierPrism-8.8.0-Portable-Windows-x64.zip) (93.35 МБ) | Поиск и копирование в сравнении, продолжение загрузки, объём кеша и проверка обновлений самой программы. |
| **8.7.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.7.0/CarrierPrism-8.7.0-Portable-Windows-x64.zip) | [CarrierPrism-8.7.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36884998/CarrierPrism-8.7.0-Portable-Windows-x64.zip) (93.32 МБ) | Сравнение выпусков, домен сервера проверки услуг, диагностика USB и точная проверка версий по SIM. |
| **8.6.5** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.6.5/CarrierPrism-8.6.5-Portable-Windows-x64.zip) | [CarrierPrism-8.6.5-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36885007/CarrierPrism-8.6.5-Portable-Windows-x64.zip) (99.99 МБ) | Сводка для 4PDA в журнале и окнах ошибок, повторная автозагрузка и уточнения по USB и откату. |
| **8.6.4** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.6.4/CarrierPrism-8.6.4-Portable-Windows-x64.zip) | [CarrierPrism-8.6.4-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36885006/CarrierPrism-8.6.4-Portable-Windows-x64.zip) (99.97 МБ) | Добавлены таймер после перезагрузки и повторное чтение по USB без перезапуска программы. |
| **8.6.3** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.6.3/CarrierPrism-8.6.3-Portable-Windows-x64.zip) | [CarrierPrism-8.6.3-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36885004/CarrierPrism-8.6.3-Portable-Windows-x64.zip) (99.96 МБ) | Исправлено извлечение профилей при коротких путях Windows. Добавлены подсказки, сводка и продолжение прерванной загрузки. |
| **8.6.2** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.6.2/CarrierPrism-8.6.2-Portable-Windows-x64.zip) | [CarrierPrism-8.6.2-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36885003/CarrierPrism-8.6.2-Portable-Windows-x64.zip) (99.95 МБ) | Исправлено обрезание рамки в «Настройках». Добавлены проверки отрисовки карточки при смене масштаба и темы. |
| **8.6.1 r2** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.6.1/CarrierPrism-8.6.1-Portable-Windows-x64-r2.zip) | [CarrierPrism-8.6.1-Portable-Windows-x64-r2.zip](https://4pda.to/forum/dl/post/36884952/CarrierPrism-8.6.1-Portable-Windows-x64-r2.zip) (99.95 МБ) | Уточнён README.txt. EXE и пакеты остались теми же, что в 8.6.1. |
| **8.6.1** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.6.1/CarrierPrism-8.6.1-Portable-Windows-x64.zip) | [CarrierPrism-8.6.1-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36885002/CarrierPrism-8.6.1-Portable-Windows-x64.zip) (99.95 МБ) | Название системы и номер сборки видны вместе. Улучшен выбор версии в узком окне и поиск в отчёте о подписях. |
| **8.6.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.6.0/CarrierPrism-8.6.0-Portable-Windows-x64.zip) | [CarrierPrism-8.6.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36885000/CarrierPrism-8.6.0-Portable-Windows-x64.zip) (99.93 МБ) | Мастер выбора профиля, проверка пакетов для iOS 27.4 beta 1 (24D5036h) и iPadOS 27.4 beta 1 (24D5036h), анализ подписей и сверка файлов с Apple. В гиде 11 примеров. В каталогах iOS 18 распознаются ещё три профиля. |
| **8.5.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.5.0/CarrierPrism-8.5.0-Portable-Windows-x64.zip) | [CarrierPrism-8.5.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36884997/CarrierPrism-8.5.0-Portable-Windows-x64.zip) (96.71 МБ) | Новое имя CarrierPrism и проверка совместимости по моделям. |
| **8.4.2** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.4.2/CarrierSelector-8.4.2-Portable-Windows-x64.zip) | [CarrierSelector-8.4.2-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36884951/CarrierSelector-8.4.2-Portable-Windows-x64.zip) (96.74 МБ) | Плавные переходы и доработанные кнопки окна. |
| **8.4.1** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.4.1/CarrierSelector-8.4.1-Portable-Windows-x64.zip) | [CarrierSelector-8.4.1-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36884995/CarrierSelector-8.4.1-Portable-Windows-x64.zip) (96.73 МБ) | Перенесено исправление из оригинальной версии CarrierSelector 7.0.1 для обновления профиля без истории на этом ПК. |
| **8.4.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.4.0/CarrierSelector-8.4.0-Portable-Windows-x64.zip) | [CarrierSelector-8.4.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36884994/CarrierSelector-8.4.0-Portable-Windows-x64.zip) (96.73 МБ) | Добавлена поддержка Windows 10 x64. |
| **8.3.0** | [Скачать с GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.3.0/CarrierSelector-8.3.0-Portable-Windows-x64.zip) | [CarrierSelector-8.3.0-Portable-Windows-x64.zip](https://4pda.to/forum/dl/post/36884950/CarrierSelector-8.3.0-Portable-Windows-x64.zip) (96.73 МБ) | Первый выпуск этой ветки на GitHub, с поддержкой iPad Wi-Fi + Cellular. |

<details>
<summary>Контрольные суммы SHA-256 предыдущих архивов GitHub</summary>

```text
9ba2606ddacb53f900c531fc9671c3413770b1769611cf2e072c536491cde353  CarrierPrism-8.14.1-Portable-Windows-x64.zip
8b73924ef968c6c5c9cbd9e301ea630f80f1e902240a58415914ca063410c41c  CarrierPrism-8.14.0-Portable-Windows-x64.zip
f045bf260d56c26cb8a905f7bb3ba604134e7743c67518cba0ad958ef50db888  CarrierPrism-8.13.1-Portable-Windows-x64.zip
36ab8e3af745ccb19aa80d42988de357ba3b2d435bb869f25d6c87518edc0e03  CarrierPrism-8.13.0-Portable-Windows-x64.zip
087f70c0b6095b7c3ae9f748b9b162a1422622e1c6f565874a5c7b07cf6b242c  CarrierPrism-8.12.0-Portable-Windows-x64.zip
0fe1cbe1d8eb7cf63082318b84b0ae7e6d594cfd09c9455244c7e68442f9d5d9  CarrierPrism-8.11.0-Portable-Windows-x64.zip
d084ee7786a6911f43b57753ca38d19950c3fdbfd42b5ac5a7cbb6d1887bedb5  CarrierPrism-8.10.0-Portable-Windows-x64.zip
9a7df16c486aca352a9cf521fe540318b0b43a47e25fa1ba6a99bc0f78cac1d2  CarrierPrism-8.9.0-Portable-Windows-x64.zip
9efe9ac39fc59fff905e2ea21bf79404dab8610504f3e6b12222f527d4f45f1a  CarrierPrism-8.8.0-Portable-Windows-x64.zip
3d3af1f14ea163c300b5ef3b132b9d88493fb603d1cde7238554aa677fe50bb3  CarrierPrism-8.7.0-Portable-Windows-x64.zip
7e1ce70f1265786bdaed4bbcae8437ffc36b0ea477cf0fdd19b9b4431fce2b77  CarrierPrism-8.6.5-Portable-Windows-x64.zip
de9ee0fdf826c06bc71367612518f757656ba8a044b3a2da263ab6c7fc16c05c  CarrierPrism-8.6.4-Portable-Windows-x64.zip
96dfce0f34025b592c9461b9b32e34274734b73d6bc9bfb9444245311b2dd389  CarrierPrism-8.6.3-Portable-Windows-x64.zip
1b939354118ba06f46b5813961b59af89bb7a09a9df440851079608819d228df  CarrierPrism-8.6.2-Portable-Windows-x64.zip
ec6969c3defce0dd81cfe5fa416a4817c9188eaca07e1e41f384dcf0330a67ef  CarrierPrism-8.6.1-Portable-Windows-x64-r2.zip
ab089fada16f028da115cffe9d1d2211adae1af0665046629805fad5cb3e595b  CarrierPrism-8.6.1-Portable-Windows-x64.zip
cd9a814d6965b15e364687c1eda184e7a6d74ff5876b58371795f5f8df54412f  CarrierPrism-8.6.0-Portable-Windows-x64.zip
77a3b1e38c4015cf07f6efcf7a538b4b7478e994316904a1355de60a43d33286  CarrierPrism-8.5.0-Portable-Windows-x64.zip
bc99722d6203ee8463da13c7175b1a0f05a9bb724c6201a8ea1d34e005e3eea5  CarrierSelector-8.4.2-Portable-Windows-x64.zip
f4159cf625eb1ee0825feab8a4815d6af3210e2d8f75fa318c15f9f66767789c  CarrierSelector-8.4.1-Portable-Windows-x64.zip
1c01819106b892fe290af94d792f93975b1c14a79f70408d21f3d148fbeb34ab  CarrierSelector-8.4.0-Portable-Windows-x64.zip
b31414fb162ff122dac3b880f285a1c641fcf7e93d3394a00fd45df7196195fb  CarrierSelector-8.3.0-Portable-Windows-x64.zip
```

</details>
