# Как собрать CarrierPrism 8.9.0 для Windows

Для работы с программой достаточно [архива Portable](https://github.com/Joska123d/CarrierPrism/releases/latest). Ниже описаны сборка из исходников и независимая проверка результата. Все команды приведены для PowerShell в папке `windows` репозитория или в корне распакованного архива исходников.

## Сборка

Понадобятся Windows x64, PowerShell 7.2 или новее, .NET SDK 11.0.101 x64 и [оригинальный ZIP CarrierSelector 7.0.1 для Windows x64](https://github.com/carrierselector/CarrierSelector/releases/tag/v7.0.1). Сценарий проверяет SHA-256 исходного архива `7fbae4b4428484866701b15244394f0056943c43825158255731bafe60efb880`. Из него берутся неизменённые комплектные профили и изображения iPhone.

```powershell
pwsh -NoProfile -File .\dev\build82.ps1 -VerifySource -BaseZip "D:\Downloads\CarrierSelector-v7.0.1-Windows-x64.zip"
```

Используйте новую папку при каждом запуске. С параметром `-VerifySource` сценарий сначала проверяет полный состав чистой папки и контрольные суммы по `Source.sha256`. Если вы меняли исходники, опустите этот параметр. Затем сценарий загружает CPython 3.15.3 из проверяемого пакета NuGet и устанавливает зависимости из `dev/requirements-315.lock` по зафиксированным хешам. Для сборки со своим локальным набором есть параметры `-PythonPackage` и `-WheelDirectory`. Для .NET нужен источник NuGet или подготовленный локальный кеш. Готовый ZIP появится в `artifacts/package`. Внутренние имена ресурсов, файла проекта и блокировки доступа к устройству сохранены для совместимости с предыдущими версиями.

Статус службы Apple в Windows читается через [System.ServiceProcess.ServiceController 11.0.1](https://www.nuget.org/packages/System.ServiceProcess.ServiceController/11.0.1) от Microsoft, лицензия MIT. Версия зафиксирована, список сторонних компонентов совпадает с `app/Assets/Notices/DotNetThirdParty.txt`. В CarrierPrism этот компонент только читает статус службы.

При публикации SDK выдаёт NETSDK1244. Извлечение управляемых сборок оставлено для работы DirectWriteForwarder и чтения проверяемых библиотек рядом с основным модулем. Файлы распаковывает среда .NET во временный каталог. Папка Data для кода не используется.

## Что проверяет сборка

В штатный прогон входят проверки подписей и справочных данных, обнаружения выпусков, обновления привязок, фильтров, справочника, iPad, списка прошивок и готового ZIP. Подключать устройство для этих сценариев не нужно.

- `qa/bundle_paths.py` проверяет чтение файлов при полном, относительном и сокращённом пути к временной папке. На томах без имён 8.3 пропускается только тест с настоящим коротким именем. Отдельные тесты проверяют отказ при перенаправлении, очистку временных файлов, остановку очереди при запрете записи и сохранение уже загруженного.
- `qa/service_host.py` проверяет извлечение только домена из настроек нужной платы, скрытие параметров запроса и отсутствие сетевого запроса. `qa/portable.py` проверяет загрузку библиотек из временной папки с путями длиннее 260 символов.
- `qa/signatures.py` сверяет контрольные примеры из настоящих каталогов Apple. В `qa/future_releases.py` новые версии iOS и iPadOS, включая 28.0, **смоделированы**. Там проверяются смена ключа, другие варианты подписи, неподдерживаемые форматы, изоляция ZIP, повторная проверка и отказ при изменении файлов.
- `qa/reference_checks.py` проверяет ограничения сетевого источника и целостность встроенной таблицы. В `engine/AppleCatalogs.zip` хранятся открытые адреса прошивок, названия и отпечатки файлов. Там нет пакетов операторов, ключей издателя или данных пользователей.
- `qa/update_bindings.py` проверяет в том числе исправление, перенесённое из исходной [CarrierSelector 7.0.1](https://github.com/carrierselector/CarrierSelector/commit/3125d49bda9a59d1161e07de72cd7e62846f8e26). Перед записью должны быть проверены все выбранные линии и подготовлены данные возврата. Повреждённую запись или запись другой SIM нельзя принимать за отсутствие истории.
- В `app/Assets/ProfileGuide.json` хранятся датированные пояснения и ссылки. В `app/Assets/GuideExamples.json` и `app/Assets/Guides/` собраны параметры 16 каталогов, 14 для iPhone и двух для iPad. Это 10 142 записи, включая повторяющиеся профили в разных выпусках. Справочник не меняет настройки SIM. В `engine/lib/profile_info.py` разбираются параметры, в `app/Domain/GuidedSetup.cs` и `app/Views/SetupWizard.cs` реализован мастер. Автономное сравнение для iPhone можно получить командой `python -B dev/table82.py artifacts/Comparison.html`.

- `qa/reference_flow.py` проверяет повторную сверку после ошибки источника и ограничение частоты запросов. `qa/companion.py` проверяет, не поменялся ли профиль второй линии. В `qa/reconnect.py` отдельно моделируются отказ в доверии, ожидание кода, отключение и повторное подключение.
- `qa/sample_checks.py` дважды создаёт набор синтетических ответов интерфейсу, сравнивает его побайтно и проверяет полный и сокращённый наборы полей.
- `qa/release_info.py` проверяет версию, параметры DPI, запрошенный уровень прав и архитектуру исполняемых файлов по данным PE. Для запуска проверки после сборки используйте команды ниже.

## Отдельная проверка запуска

Помощник собирается после основного EXE. Он использует системную .NET Framework 4.8, а для компиляции нужен Roslyn из того же SDK. В него включается SHA-256 именно вашего EXE. Новая сборка исходников может отличаться от опубликованного файла, поэтому для неё помощник собирают заново.

```powershell
$py = '.\tmp\kit315\python.exe'
$app = 'artifacts/rebuilt/CarrierPrism.exe'
pwsh -NoProfile -File .\dev\startcheck.ps1 -App $app -OutputDirectory .\artifacts\startup
& $py -B qa/release_info.py --exe $app --startup artifacts/startup/CarrierPrism.StartCheck.exe
```

Сценарий требует новую папку. Файл `Pinned.cs` в ней нужен для проверки сборки. В архив помощника входят только EXE и инструкция. Вариант `-Lab` содержит тесты и не предназначен для распространения.

## Независимая сверка с Apple

Контрольные данные версии 8.9.0 включают 626 сочетаний модели, платы и выпуска. В 310 396 записях встречается 84 461 уникальный отпечаток. Полные OTA-архивы Apple проверяются так же, как образы IPSW. Для каждого нужны точные данные модели, платы и сборки.

Следующие проверки запускаются отдельно. Первая команда показывает список встроенных каталогов без интернета. Вторая по сети сверяет два примера для iOS 27.4 beta 1 (24D5036h) и iPadOS 27.4 beta 1 (24D5036h). Она повторно получает файлы из образа Apple, проверяет манифест, состав каталога, отпечатки и каждую группу подписи по встроенным открытым ключам. Данные из пользовательского кеша при этом не используются.

```powershell
$py = '.\tmp\kit315\python.exe'
& $py -B qa/resurvey.py
& $py -B qa/resurvey.py --target iPhone17,2_d94_24D5036h --target iPad13,2_j308_24D5036h
```

Параметр `--all --save tmp/survey` выполняет полный повторный сбор метаданных в новую папку и в конце сравнивает восстановленную таблицу с исходной побайтно. Это много гигабайт трафика. Если Apple закроет доступ к старой прошивке, такой прогон завершится с ошибкой. Для обычной сборки он не требуется.

Для проверки опубликованного формата приложения используйте следующие команды после сборки. Команда с `--tag liveph` проверит поиск, каталог, предпросмотр параметров, скачивание и повторное чтение без сети для iOS 27.4 beta 1 (24D5036h). Сценарий `qa/check_archive.py` использует полученный результат, проверяет отдельный ZIP в чистой папке, отказывает после изменения содержимого и переносит проверенные оригиналы в тестовый кеш. На повторном прогоне задайте новое имя вместо `liveph` в обеих командах.

```powershell
# В том числе ранний полный OTA для iPadOS 18.0 beta 3 (22A5307f)
& $py -B qa/check_release.py --tag earlypad --product iPad11,7 --build 22A5307f --beta --bundle MegaFon_ru MTS_ru
# На NTFS с поддержкой имён 8.3 повторите случай из темы 4PDA.
& $py -B qa/check_release.py --tag shortpath --short-temp --product iPhone17,2 --build 24D5036h --beta --bundle MTN_cy MegaFon_ru
& $py -B qa/check_release.py --tag liveph --product iPhone17,2 --build 24D5036h --beta --bundle MTN_cy MobiCom_mn MTS_ru MegaFon_ru
& $py -B qa/check_archive.py --prior liveph
& $py -B qa/check_partial_archive.py
```

Сценарий `qa/check_partial_archive.py` проверяет реальный пример iPadOS 18.2 beta 2 (22C5125e). Содержимое обоих профилей совпадает с файлами из прошивки, но подтвердить подпись удаётся только у MTS_ru. Тест проверит, что MySIM остаётся в ZIP.

Эти сценарии используют режим работы с файлами без доступа к USB. Клиенту нужны работающий интернет и доступ к соответствующим серверам Apple.

## Проверка подключения после перезагрузки

При сборке автоматически запускается тест qa/reconnect.py. Он имитирует потерю USB, блокировку устройства, подмену телефона, конфликт SIM и зависший ответ. Сокращённые тайм-ауты действуют только в тестах. Рабочие лимиты составляют 60 секунд для обнаружения отключения и 120 секунд для возврата устройства с проверкой профилей. Команда «Не ждать» доступна только после завершения передачи и команды перезагрузки.

Для дополнительной проверки на виртуальном телефоне нужны исходная папка проекта с legacy_fixtures/fake_phone.py и отдельный тестовый кеш. В нём должны быть индекс iPhone18,1 для iOS 27.2.1 (24B156) и пакеты Tele2_ru, MegaFon_ru, MTN_cy и MobiCom_mn версии 73.0 для V53. Сценарий использует копию кеша и две вымышленные SIM. Передача на физическое устройство исключена.

    & $py -B qa/check_release.py --tag native17pro --product iPhone18,1 --build 24B156 --bundle Tele2_ru MegaFon_ru MTN_cy MobiCom_mn
    & $py -B qa/reconnect_virtual.py --original .. --cache tmp/native17pro/Data/cdn

Для связи проверок между собой можно использовать чистый кеш qa/check_release.py для iPhone 17 Pro с iOS 27.3 (24C69) или iPhone 16 Pro Max с iOS 27.4 beta 1 (24D5036h). Запросите Tele2_ru, MegaFon_ru, MTN_cy и MobiCom_mn. Укажите соответствующую папку тестового кеша и код сборки.

    & $py -B qa/reconnect_virtual.py --original .. --cache tmp/current17pro/Data/cdn --build 24C69
    & $py -B qa/reconnect_virtual.py --original .. --cache tmp/same16pm/Data/cdn --build 24D5036h

Тест `split` проверяет разные домены для двух выбранных SIM. В `higher`, `partial` и `alias` проверяются более новая версия, частичное совпадение и похожий номер версии. Для каждой сборки действуют свои исходные профили.

## Проверка кеша и устойчивости к сбоям

В обычную сборку входят `qa/pipeline.py` и `qa/release_info.py`. Первый сценарий создаёт временные папки и проверяет чтение профилей, отмену, очистку, отказы диска и прерывания между шагами сохранения копии. Второй сверяет номер версии, имена ZIP и ссылки до упаковки. Доступ к устройству для этих тестов не требуется.

Для повторения замера подготовьте отдельную копию полного кеша iPhone 17 Pro с iOS 27.2.1 (24B156). В ней должны находиться 679 пакетов Apple и индекс этой сборки. Запускайте после создания `artifacts/portable/profiles.zip`.

~~~powershell
& $py -B qa/inventory_cost.py --cache 'D:\Test\Data\cdn' --repeat 5 --output tmp/inventory.json
& $py -B qa/inventory_cost.py --cache 'D:\Test\Data\cdn' --repeat 3 --exercise --batch --output tmp/repeat.json
~~~

Замер включает чтение файлов, проверку подписей, вычисление параметров, построение 681 строки и работу счётчиков. Время сети и отрисовки окна в него не входит. Для сравнения версий используйте один компьютер и одинаковые данные. В отчёт попадают длительность, число операций и контрольная сумма результата.

## Обновление предыдущих версий

После штатной сборки укажите путь к одному из официальных для этого проекта ZIP. `qa/upgrade.py` сверит SHA-256 старого архива и EXE. Он использует отдельную папку, тестовые настройки и искусственные данные, проверяет переход на новую версию, запуск предыдущей и повторное обновление.

```powershell
$zip = 'artifacts/package/CarrierPrism-8.9.0-Portable-Windows-x64.zip'
& $py -B qa/upgrade.py 'D:\Downloads\CarrierPrism-8.8.0-Portable-Windows-x64.zip' $zip
& $py -B qa/upgrade.py 'D:\Downloads\CarrierPrism-8.7.0-Portable-Windows-x64.zip' $zip
& $py -B qa/upgrade.py 'D:\Downloads\CarrierPrism-8.6.5-Portable-Windows-x64.zip' $zip
& $py -B qa/upgrade.py 'D:\Downloads\CarrierPrism-8.6.4-Portable-Windows-x64.zip' $zip
& $py -B qa/upgrade.py 'D:\Downloads\CarrierPrism-8.6.3-Portable-Windows-x64.zip' $zip
& $py -B qa/upgrade.py 'D:\Downloads\CarrierPrism-8.6.2-Portable-Windows-x64.zip' $zip
& $py -B qa/upgrade.py 'D:\Downloads\CarrierPrism-8.6.1-Portable-Windows-x64-r2.zip' $zip
& $py -B qa/upgrade.py 'D:\Downloads\CarrierPrism-8.6.1-Portable-Windows-x64.zip' $zip
& $py -B qa/upgrade.py 'D:\Downloads\CarrierPrism-8.6.0-Portable-Windows-x64.zip' $zip
& $py -B qa/upgrade.py 'D:\Downloads\CarrierPrism-8.5.0-Portable-Windows-x64.zip' $zip
& $py -B qa/upgrade.py 'D:\Downloads\CarrierSelector-8.4.2-Portable-Windows-x64.zip' $zip
```

## Интерфейс в Windows 10 и 11

Параметры оформления выбирает `app/Infrastructure/WindowsDesktop.cs`. Манифест включает PerMonitorV2. В Windows 11 доступны дополнительные атрибуты DWM и команда Snap Layouts. После обычной сборки из тех же исходников можно отдельно получить тестовую версию Lab. Она не попадает в Portable.

Для сценариев с демонстрационным устройством `qa/sample_views.py` сам создаёт тестовые ответы на основе справочника в исходниках. У них условные идентификаторы сеанса и вымышленные линии. Подключать телефон или копировать свою папку Data не нужно. Два старых выпуска для проверки уведомлений воспроизводятся на фиксированных датах. Сценарий `compareprofiles` намеренно имитирует старый формат с 16 полями. Все остальные новые примеры используют полный набор из 31 поля.

```powershell
dotnet publish app/CarrierSelector.csproj -c Release -r win-x64 --no-restore -p:Lab=true -p:PublishSingleFile=false -o tmp/lab86
$env:CS_LAB='lab86'
$env:CS_QA_WINDOWS_BUILD='19045'
python -B qa/desktop.py windows10 actualdesktop
python -B qa/desktop.py supported actualcompat
python -B qa/desktop.py setup wizard
python -B qa/desktop.py verification releaseproof
python -B qa/desktop.py zipframe archiveedges
python -B qa/desktop.py afterboot reconnect
python -B qa/desktop.py report support
python -B qa/desktop.py profiles handbook
python -B qa/desktop.py transfer interruption
python -B qa/desktop.py resume resume
python -B qa/desktop.py split splitbatch
python -B qa/desktop.py review reviewchanges
python -B qa/desktop.py ziponly profilezip
python -B qa/desktop.py compare compareprofiles
python -B qa/desktop.py storage storagechecks
python -B qa/desktop.py catalog catalogchecks
python -B qa/desktop.py project projectcheck
python -B qa/desktop.py software softwarecheck
foreach ($mode in 'trio','radio','review','modelgoals','filterscope','snapshot','historyfacts','referencenote','serviceui','trustresponse','journalcount','welcomecheck') {
    python -B qa/desktop.py "win10$mode" $mode
    if ($LASTEXITCODE -ne 0) { throw $mode }
}
```

Сценарий `archiveedges` проверяет нижнюю рамку «Проверить ZIP», соседнюю кнопку и окна проверки архива. На отдельном дереве WPF он отрисовывает настоящую карточку настроек в двух темах, на двух ширинах и при повторных сменах масштаба от 100 до 400%. Проверяются обрезка родительскими элементами и цвет пикселей по четырём сторонам кнопки. Масштаб Windows не меняется.

В сценарии «support» используется тестовый буфер обмена. Проверяются точное совпадение сводки с подсказкой, отсутствие придуманных номеров и идентификаторов, отказ занятого буфера и повторное копирование, поиск по дате и недоступность архивного файла. Сценарий «releaseproof» проверяет повторную автозагрузку после обрыва связи и неполного ответа. Отдельно при сборке проверяются обезличивание записей журнала и чтение его старого формата.

Потребуется Python с pywin32. Тест использует изолированный рабочий стол. Для оформления Windows 11 замените 19045 на 22631 и выберите новые имена тестовых папок. Подмена номера действует только в Lab и проверяет выбор поведения программы. Драйверы и работу на самой Windows 10 нужно проверять отдельно. Сценарий `interruption` проверяет выборочное продолжение очереди, отсутствие путей и служебных идентификаторов в сводке и доступность кнопок в окнах разной ширины. Демонстрационные сценарии создают собственные примеры в каталоге прогона. Для интеграционных проверок `actualcounts` и `actualversions` нужен контрольный кеш в `tmp/virtual2/fs/cdn`. Для проверки анимации оставьте включёнными системные эффекты. Для измерения анимации на обычном рабочем столе есть переменная `$env:CS_QA_VISIBLE='1'` и сценарий `motiongpu`. На скрытом рабочем столе Windows может пропускать кадры.

Статическая проверка прямых импортов требует pefile из зафиксированного набора Python и [Microsoft.Windows.SDK.CPP.x64 10.0.19041.5](https://www.nuget.org/packages/Microsoft.Windows.SDK.CPP.x64/10.0.19041.5). Подпись пакета можно проверить через `dotnet nuget verify`.

```powershell
& $py -B qa/desktop_api.py tmp/lab86 microsoft.windows.sdk.cpp.x64.10.0.19041.5.nupkg tmp/desktop-api.json
```

Динамически загружаемые функции проверяются отдельно в интерфейсе. См. документацию Microsoft для [ProcessPrng](https://learn.microsoft.com/en-us/windows/win32/seccng/processprng) и [_CorDllMain](https://learn.microsoft.com/en-us/dotnet/framework/unmanaged-api/hosting/cordllmain-function).

Сборка проверялась на Windows 11 x64. Запись и возврат профиля на физической SIM или eSIM в эти проверки не входили. Ссылки на основные проекты и лицензии включены в программу. Основа распространяется по лицензии MIT. Обозначения и изображения операторов принадлежат их владельцам.
