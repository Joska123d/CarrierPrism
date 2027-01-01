# Как проверить привязку после другой программы

[Инструкция для Windows](Windows.md#assignments) · [Поддерживаемые устройства](Compatibility.md) · [English](#english)

Если телефон работает нормально и вы хотите узнать, какой профиль выбран, начните со **сверки**. Для неё достаточно разблокировать iPhone, подключить его по USB и открыть **Восстановление → Сверить привязки → Прочитать по USB**. Сохранять или менять профиль для этой проверки не нужно.

> <img src="caution.svg" alt="" width="18" height="18" align="absmiddle"> **Все действия с iPhone или iPad вы выполняете на свой страх и риск.** Автор не несёт ответственности за возможные последствия.

## Перед любым изменением

[Частые вопросы](FAQ.md#safe) доступны без интернета в самой программе по **Ctrl + F1**. История SIM показывает различия двух состояний. После прерывания связи разблокируйте устройство и сравните обе линии по USB. Не повторяйте запись, пока результат неясен.

1. Сделайте резервную копию устройства. В **Восстановление → Проверить файлы** сверьте исходную запись и пакет возврата для нужной линии. В **Истории SIM** нажмите **Сохранить снимок**, выберите подпись и нажмите **Сохранить**. Закройте программу и скопируйте всю её папку вместе с Data. Снимок нужен для сравнения и не содержит пакетов.
2. Если приложение сообщает, что результат не подтверждён, сначала прочитайте устройство по USB. Сверьте **обе** линии, даже если меняли только одну.
3. При двух SIM одного оператора подтвердите сопоставление вручную. Если отличить их не удаётся, остановитесь на сравнении и не отправляйте пакет.

## Как выбрать действие

| Что известно | Что проверить |
|---|---|
| Нужно вернуть профиль по записи в Data | Откройте **Вернуть исходный профиль**. Сверьте название и версию в плане. Если профиль раньше меняли, запись в Data может отличаться от заводских настроек. Привязка может сохраниться. |
| Нужно отменить обновление профиля на iPhone | В строке **Откатить обновление** нажмите **Найти точку**. Для нужной SIM должен сохраниться пакет, который использовался перед обновлением. |
| Пакет устанавливали через IPCC, например в CarrierSelector | На поддерживаемом iPhone можно запросить **Сбросить привязку** для одной SIM. Прежняя папка Data для этого запроса не обязательна. Ход проверки описан [в инструкции](Windows.md#assignment-reset). |
| Остались файлы CarrierSIM | Сохраните папку `runs`. В окне сверки откройте **История CarrierSIM…** и выберите один поддерживаемый `plan.json`, `result.json` или `journal.json`. План показывает намерение, журнал и результат описывают прошлую операцию. Текущий профиль проверяйте по USB. |
| Профиль назначили через CarrierSIM или AirLift | Такой способ мог создать отдельное правило для идентификатора SIM. Обычный сброс IPCC не подтверждает, что это правило исчезло. [Автор CarrierSelector объясняет различие](https://github.com/carrierselector/CarrierSelector/releases/tag/v6.2). |
| Программа неизвестна или старой истории нет | Сравните данные каждой линии с каталогом именно её сборки. Из одного названия или номера версии нельзя определить, кто установил профиль. |
| В настройках iPhone установлен отдельный профиль конфигурации | Файлами конфигурации управляет сама iOS. [Инструкция Apple](https://support.apple.com/ru-ru/guide/iphone/iph6c493b19/ios) относится к этому виду профиля. Удаление чужих настроек VPN или управления устройством не снимает правило оператора. |

**Сверьте версию перед возвратом.** Пометка «есть в каталоге» означает, что программа нашла нужную версию в списке. Для получения файла может понадобиться интернет. В истории номера 73.0 и 73.0.0 считаются равными. Для подготовки возврата из каталога номер должен совпасть точно. Если сохранена версия 73.0, программа не подставит 72.0 или 73.0.0.

На iPhone в плане может появиться ранее проверенная копия того же профиля с более новой версией. Она должна быть подготовлена для этой SIM, модели и сборки iOS. Если нужна именно прежняя версия, сравните название и номер в плане с исходной записью в Data. При расхождении отмените операцию. Наличие проверенного файла само по себе не разрешает запись на устройство.

## Что считать результатом

Если вы выбрали сброс, отметьте **только нужную SIM** и проверьте её ещё раз в окне подтверждения. Сброс может изменить сотовые настройки. Не отключайте кабель до завершения операции. Сохраните файлы возврата и резервную копию устройства.

1. Программа ищет новое событие сброса для выбранной SIM и повторно читает профиль после перезагрузки. Сообщение об отправке пакета само по себе ничего не подтверждает.
2. Сравните обе линии. Допустим, для первой ожидался `Tele2_ru`, для второй — `MegaFon_ru`. Вторая должна остаться без изменений. Если совпали только названия и версии, происхождение профилей всё ещё неизвестно.
3. При следующей обычной перезагрузке можно ещё раз прочитать устройство по USB без повторной записи. Если старый профиль вернулся или результат не подтверждён, сохраните историю и остановитесь. Не удаляйте eSIM для проверки.

### Название совпало, версия неизвестна

Если iPhone сообщил по USB только название профиля, по нему нельзя выбрать между двумя версиями. Например, по строке `MTN_cy` нельзя определить, стоит ли на устройстве версия 72.0 или 74.0. В 8.14.2 в таком случае ни одна из строк каталога не помечается как активная. Разблокируйте устройство и повторите **чтение по USB**.

### Профиль сверили, но появилась надпись о неполной квитанции

Квитанция хранит на компьютере сведения об этапах операции. Если одну из записей сохранить не удалось, результат проверки устройства и предупреждение о файле показываются отдельно.

- Когда новое чтение подтвердило профиль, не отправляйте его ещё раз ради записи в журнале. Проверьте свободное место и доступ к папке Data.
- Когда результат не подтверждён, сначала прочитайте устройство по USB без записи. Сравните обе SIM с исходным снимком. Если по-прежнему есть расхождение, откройте [обратную связь](FAQ.md#help) сочетанием **Ctrl + F1**. Не публикуйте папку Data и файлы квитанций.

## Ограничение CarrierSIM

**Что делает «Вернуть штатные» в CarrierSIM для macOS?** В [сообщении разработчика на 4PDA](https://4pda.to/forum/index.php?showtopic=1055886&view=findpost&p=146341524) эта кнопка упоминается и для тех, кто пользовался старой версией. В окне подтверждения [CarrierSIM 1.5.1 (12) и 1.5.6 (18)](https://4pda.to/forum/index.php?showtopic=1055886&view=findpost&p=145284237) уточняется, что при сбросе IPCC старое правило AirLift остаётся. На iOS 27.2 и новее программа указывает именно IPCC. Поэтому после сброса может снова появиться профиль, назначенный через AirLift. Повторять сброс ради удаления этого правила не стоит.

В [документации CarrierSIM](https://github.com/ios-bundles/CarrierSIM/blob/master/README.txt) разграничены снятие привязки и восстановление незавершённой операции. Копия, сделанная перед последней операцией, уже может содержать более раннее правило. Начиная с iOS 27.2 beta 3 (24B5099f) прежний способ изменения таких правил ограничен. Для iOS 27.2.1 (24B156) снятие всех правил AirLift без стирания устройства или замены SIM не подтверждено. Сброс сетевых настроек не решает эту задачу.

**Почему встречаются сообщения об успешном снятии привязки?** В [сообщении № 6724 на 4PDA](https://4pda.to/forum/index.php?showtopic=1055886&st=6720) участник уточнил, что вернул штатный профиль ещё на **iOS 27.1**. До iOS 27.2.1 он обновился уже после этого. По такому отзыву нельзя сделать вывод, что та же операция доступна на новой системе.

На iPad доступна сверка. Для возврата нужны запись в Data и точный исходный пакет этой же сборки iPadOS. Сброс привязки, обновление привязанного пакета и откат такого обновления на iPad недоступны. Запись и возврат на физическом iPad не проверялись.

<a id="english"></a>

## English

> <img src="caution.svg" alt="" width="18" height="18" align="absmiddle"> **You make changes to your iPhone or iPad at your own risk.** The author is not responsible for any consequences.

Press **Ctrl + F1** for the [recovery FAQ](FAQ.en.md#safe) in the app, even when offline.

Back up the device. Open **Recovery → Verify files** and check the original record and recovery package for your line. In **SIM history**, choose **Save snapshot**, select a label and choose **Save**. Close the app and copy the entire folder, including Data. Snapshots do not contain the recovery packages. After an interrupted operation, unlock the device and check each line over USB. If you cannot match two lines on the same carrier confidently, stop before sending a package.


Open **Recovery → Check assignments → Read via USB**. The active name and version cannot identify which app installed the profile. A local CarrierSIM report describes a past operation only.

**Restore original profile** uses the record in Data. If someone changed the profile earlier, the saved record may differ from the factory settings. Check the package version in the plan. **Roll back update → Find restore point** on iPhone looks for the package in use on that SIM immediately before the update.

**Check the version before restoring.** A catalog entry means that CarrierPrism found the version in the list. You may still need an internet connection to get the file. SIM history treats 73.0 and 73.0.0 as equivalent. Preparing a recovery package from the catalog requires the exact version. For a saved 73.0, CarrierPrism will not substitute 72.0 or 73.0.0.

On iPhone, the plan can show a newer copy of the same profile previously verified for that SIM, model and iOS build. If you need the exact original version, compare the name and version in the plan with the saved record in Data. Cancel if they differ. Having a verified file does not itself authorize writing to your device.

**On a supported iPhone**, choose **Select only SIM 1** or **Select only SIM 2**. This changes only the checkboxes. To reset an IPCC assignment, return to **Recovery**, choose **Reset…** under **Reset assignment** and review the confirmation. After the restart, open **Check assignments → Read via USB** again. Check the operation result and both profiles. If the result is uncertain, keep your recovery files and avoid repeated writes. Do not delete the eSIM as a test.

**On iPad Wi-Fi + Cellular**, you can check assignments. Restoring a profile requires a record in Data and the exact original package for the same iPadOS build. Assignment reset, updating an assigned package and rolling back that update are unavailable. Writing and restoring on a physical iPad remain untested.

**What does “Вернуть штатные” do in CarrierSIM for macOS?** The [developer’s announcement](https://4pda.to/forum/index.php?showtopic=1055886&view=findpost&p=146341524) mentions the button for people who used an earlier release. The confirmation text in [CarrierSIM 1.5.1 (12) and 1.5.6 (18)](https://4pda.to/forum/index.php?showtopic=1055886&view=findpost&p=145284237) explains the limit. On iOS 27.2 and later the app uses IPCC. Resetting that assignment leaves an older AirLift rule in place, so the earlier profile may reappear. Repeating the IPCC reset will not remove that rule.

On iOS 27.2.1 (24B156), we have no verified way to remove a legacy AirLift rule while keeping the same SIM and all device data intact. Restoring a saved carrier package is a separate operation. A matching profile name alone cannot prove that the old rule is gone.

### The name matches but the version is missing

If the iPhone reports only `MTN_cy` over USB, you cannot tell whether it is running 72.0 or 74.0. In 8.14.2 neither version gets the active label in that case. Unlock the device and **read it over USB** again.

### The profile was verified but the receipt may be incomplete

The receipt records the steps of the operation on the PC. If one step could not be saved, CarrierPrism shows the file warning separately from the result of reading the device again.

- If a fresh USB check confirmed the profile, do not send it again just to regenerate the receipt. Check free disk space and write access to Data.
- If the result is still uncertain, read the device over USB without writing to it. Compare both SIMs with the original snapshot. If the discrepancy remains, press **Ctrl + F1** for [Feedback](FAQ.en.md#help). Keep Data and receipt files private.

### CarrierSIM history

Under **Recovery → Check assignments**, choose **CarrierSIM history…**. You can view one original [CarrierSIM](https://github.com/ios-bundles/CarrierSIM/blob/master/README.txt) file at a time without connecting a device.

| File | What it tells you |
|---|---|
| `plan.json` | What was planned before a write or removal. It cannot confirm completion. |
| `result.json` | The recorded outcome. After a rollback, the packages listed may refer to an earlier attempt. |
| `journal.json` | What happened during one stage. Completing a stage does not establish the final result. |

Choose a local file up to 128 KiB. CarrierPrism accepts supported formats from local storage and rejects archives, shortcuts and network paths. The app reads the file locally and hides package names outside the built-in guide. The summary cannot confirm the current assignment or authorize a write or reset. [File details](Windows.md#carriersim-history)
