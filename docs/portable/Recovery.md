# Как проверить привязку после другой программы

[Инструкция для Windows](Windows.md#assignments) · [Поддерживаемые устройства](Compatibility.md) · [English](#english)

Если телефон работает нормально и вы хотите узнать, какой профиль выбран, начните со **сверки**. Для неё достаточно разблокировать iPhone, подключить его по USB и открыть **Восстановление → Сверить привязки → Прочитать по USB**. Сохранять или менять профиль для этой проверки не нужно.

## Перед любым изменением

1. Сохраните прежнюю папку с данными, затем откройте **Восстановление → История SIM → Сохранить снимок**. Снимок помогает сравнить сведения. Для возврата потребуются отдельные файлы.
2. Если приложение сообщает, что результат не подтверждён, сначала прочитайте устройство по USB. Сверьте **обе** линии, даже если меняли только одну.
3. При двух SIM одного оператора подтвердите сопоставление вручную. Если отличить их не удаётся, остановитесь на сравнении и не отправляйте пакет.

## Как выбрать действие

| Что известно | Что проверить |
|---|---|
| Пакет устанавливали через IPCC, например в CarrierSelector | На поддерживаемом iPhone можно запросить **Сбросить привязку** для одной SIM. Прежняя папка Data для этого запроса не обязательна. Ход проверки описан [в инструкции](Windows.md#assignment-reset). |
| Остались файлы CarrierSIM | Сохраните папку `runs`. В окне сверки откройте **История CarrierSIM…** и выберите один поддерживаемый `plan.json`, `result.json` или `journal.json`. План показывает намерение, журнал и результат описывают прошлую операцию. Текущий профиль проверяйте по USB. |
| Профиль назначили через CarrierSIM или AirLift | Такой способ мог создать отдельное правило для идентификатора SIM. Обычный сброс IPCC не подтверждает, что это правило исчезло. [Автор CarrierSelector объясняет различие](https://github.com/carrierselector/CarrierSelector/releases/tag/v6.2). |
| Программа неизвестна или старой истории нет | Сравните данные каждой линии с каталогом именно её сборки. Из одного названия или номера версии нельзя определить, кто установил профиль. |
| В настройках iPhone установлен отдельный профиль конфигурации | Файлами конфигурации управляет сама iOS. [Инструкция Apple](https://support.apple.com/ru-ru/guide/iphone/iph6c493b19/ios) относится к этому виду профиля. Удаление чужих настроек VPN или управления устройством не снимает правило оператора. |

## Что считать результатом

Если вы выбрали сброс, отметьте **только нужную SIM** и проверьте её ещё раз в окне подтверждения. Сброс может изменить сотовые настройки. Не отключайте кабель до завершения операции. Сохраните файлы возврата и резервную копию устройства.

1. Программа ищет новое событие сброса для выбранной SIM и повторно читает профиль после перезагрузки. Сообщение об отправке пакета само по себе ничего не подтверждает.
2. Сравните обе линии. Допустим, для первой ожидался `Tele2_ru`, для второй — `MegaFon_ru`. Вторая должна остаться без изменений. Если совпали только названия и версии, происхождение профилей всё ещё неизвестно.
3. При следующей обычной перезагрузке можно ещё раз прочитать устройство по USB без повторной записи. Если старый профиль вернулся или результат не подтверждён, сохраните историю и остановитесь. Не удаляйте eSIM для проверки.

## Ограничение CarrierSIM

**Что делает «Вернуть штатные» в CarrierSIM для macOS?** В [сообщении разработчика на 4PDA](https://4pda.to/forum/index.php?showtopic=1055886&view=findpost&p=146341524) эта кнопка упоминается и для тех, кто пользовался старой версией. В окне подтверждения [CarrierSIM 1.5.1 (12) и 1.5.6 (18)](https://4pda.to/forum/index.php?showtopic=1055886&view=findpost&p=145284237) уточняется, что при сбросе IPCC старое правило AirLift остаётся. На iOS 27.2 и новее программа указывает именно IPCC. Поэтому после сброса может снова появиться профиль, назначенный через AirLift. Повторять сброс ради удаления этого правила не стоит.

В [документации CarrierSIM](https://github.com/ios-bundles/CarrierSIM/blob/master/README.txt) разграничены снятие привязки и восстановление незавершённой операции. Копия, сделанная перед последней операцией, уже может содержать более раннее правило. Начиная с iOS 27.2 beta 3 (24B5099f) прежний способ изменения таких правил ограничен. Для iOS 27.2.1 (24B156) снятие всех правил AirLift без стирания устройства или замены SIM не подтверждено. Сброс сетевых настроек не решает эту задачу.

**Почему встречаются сообщения об успешном снятии привязки?** В [сообщении № 6724 на 4PDA](https://4pda.to/forum/index.php?showtopic=1055886&st=6720) участник уточнил, что вернул штатный профиль ещё на **iOS 27.1**. До iOS 27.2.1 он обновился уже после этого. По такому отзыву нельзя сделать вывод, что та же операция доступна на новой системе.

На iPad доступна сверка. Для возврата нужен точный исходный пакет этой же сборки. Сброс привязки на iPad отключён.

<a id="english"></a>

## English

Back up your Data folder. Under **Recovery → SIM history**, save a snapshot before making changes. Snapshots are for comparison only. Keep the actual recovery files. After an interrupted operation, read the device over USB and check both lines. If two lines on one carrier cannot be paired confidently, stop before sending a package.


Open **Recovery → Check assignments** and read the device over USB. Comparing the active name and version against the catalog does not identify the installer. A local CarrierSIM report describes a past operation only.

**On a supported iPhone**, choose **Select only SIM 1** or **Select only SIM 2**. This changes only the checkboxes. To reset an IPCC assignment, return to **Recovery**, choose **Reset…** under **Reset assignment** and review the confirmation. After the restart, open **Check assignments → Read via USB** again. Check the operation result and both profiles. If the result is uncertain, keep your recovery files and avoid repeated writes. Do not delete the eSIM as a test.

**On iPad Wi-Fi + Cellular**, you can check assignments. Restoring a profile requires the exact original package for the same iPadOS build. Assignment reset is unavailable.

**What does “Вернуть штатные” do in CarrierSIM for macOS?** The [developer’s announcement](https://4pda.to/forum/index.php?showtopic=1055886&view=findpost&p=146341524) mentions the button for people who used an earlier release. The confirmation text in [CarrierSIM 1.5.1 (12) and 1.5.6 (18)](https://4pda.to/forum/index.php?showtopic=1055886&view=findpost&p=145284237) explains the limit. On iOS 27.2 and later the app uses IPCC. Resetting that assignment leaves an older AirLift rule in place, so the earlier profile may reappear. Repeating the IPCC reset will not remove that rule.

On iOS 27.2.1 (24B156), we have no verified way to remove a legacy AirLift rule while keeping the same SIM and all device data intact. Restoring a saved carrier package is a separate operation. A matching profile name alone cannot prove that the old rule is gone.

### CarrierSIM history

Under **Recovery → Check assignments**, choose **CarrierSIM history…**. You can view one original [CarrierSIM](https://github.com/ios-bundles/CarrierSIM/blob/master/README.txt) file at a time without connecting a device.

| File | What it tells you |
|---|---|
| `plan.json` | What was planned before a write or removal. It cannot confirm completion. |
| `result.json` | The recorded outcome. After a rollback, the packages listed may refer to an earlier attempt. |
| `journal.json` | What happened during one stage. Completing a stage does not establish the final result. |

Choose a local file up to 128 KiB. CarrierPrism accepts supported formats from local storage and rejects archives, shortcuts and network paths. The app reads the file locally and hides package names outside the built-in guide. The summary cannot confirm the current assignment or authorize a write or reset. [File details](Windows.md#carriersim-history)
