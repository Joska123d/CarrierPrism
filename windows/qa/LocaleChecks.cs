#if QA
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task LocaleChecks(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click,string folder)
    {
        var readings=new Dictionary<string,string[]>();
        static IEnumerable<string> Visible(DependencyObject parent)
        {
            if(parent is UIElement {IsVisible:false} or TextBoxBase)return Array.Empty<string>();
            if(parent is TextBlock block)return [block.Text];
            return Enumerable.Range(0,VisualTreeHelper.GetChildrenCount(parent))
                .SelectMany(i=>Visible(VisualTreeHelper.GetChild(parent,i)));
        }
        resize(1248,830);
        foreach(Section section in Sections.Keys)
        {
            Navigate(section);
            await wait(235);
            readings["ru-"+section]=Visible(stage).Where(t=>t.Length!=0).Distinct().ToArray();
        }
        Navigate(Section.Settings);
        await wait(250);
        click(languageEn);
        await wait(280);
        Lab.Require(Locale.English&&preferences.Language=="en"&&pageHeading.Text=="Settings","English selection");
        var safetyLabels=new (string Ru,string En)[]
        {
            ("Билайн WiFiCall",
                "Beeline WiFiCall"),
            ("В этом файле для того же параметра указано «Выключено».",
                "This file sets the same option to “Off”."),
            ("Время ожидания подключения истекло. Команда не отправлена.",
                "Connection timed out. No command was sent."),
            ("Завершить только ожидание. Отправленный профиль мог уже вступить в силу.",
                "Only stop waiting. The profile already sent to the device may have taken effect."),
            ("Неизвестный тип подтверждения. Операция остановлена.",
                "Unknown confirmation type. Operation stopped."),
            ("Операция отменена. Устройство не изменено.",
                "Operation canceled. The device was not changed."),
            ("Отключение по USB не замечено. Перезагрузка не подтверждена.",
                "No USB disconnection was detected. Restart not confirmed."),
            ("У iPad нет подходящего исходного пакета. Пакеты iPhone исключены.",
                "This iPad has no matching original package. iPhone packages are excluded."),
            ("Удаление отменено. Кеш не изменён.",
                "Deletion canceled. The cache is unchanged."),
            ("Удаление отменено. Файлы сохранены.",
                "Deletion canceled. Your files were kept."),
            ("Устройство не сообщило модель и плату. Установка недоступна.",
                "The device did not report its model and board. Installation is unavailable."),
            ("В избранное · MTN_cy · все версии",
                "Add to favorites · MTN_cy · all versions"),
            ("Убрать из избранного · MTN_cy · все версии",
                "Remove from favorites · MTN_cy · all versions"),
            ("Штатный профиль не определён",
                "Stock profile not identified"),
            ("не начата. Повтор может удалить привязку.",
                "did not start. Trying again may remove the assignment."),
            ("пакет восстановления изменился после проверки. Установка не начата",
                "the recovery package changed after verification. Installation did not start"),
            ("состав SIM изменился перед отправкой. Пакет не отправлен",
                "the SIM configuration changed before sending. The package was not sent"),
            ("текущий профиль SIM изменился перед отправкой UPDATE; пакет не отправлялся",
                "the active SIM profile changed before UPDATE. The package was not sent"),
            ("текущий профиль SIM изменился после подтверждения. Пакет не отправлен",
                "the active SIM profile changed after confirmation. The package was not sent"),
            ("устройство ответило, данные на ПК сохранены не полностью",
                "the device responded. Some data was not saved on this computer"),
            ("В каталоге для этой сборки указана другая версия ОС. Сохранили ваш выбор. Сверьте его с устройством и обновите список.",
                "The catalog lists a different OS version for this build. We kept your selection. Check it against your device and refresh the list."),
            ("В каталоге совпали название и версия нескольких профилей. По данным SIM нельзя определить источник активного файла.",
                "Several profiles in the catalog have the same name and version. The SIM does not identify which copy is active."),
            ("В основных ключах есть неполные данные. Связанные настройки помогают сравнить файлы. Работу услуги нужно проверить на своей SIM.",
                "Some key settings are missing. Related settings help you compare files. Test the service on your SIM."),
            ("В основных ключах профилей нет явных значений. По ним нельзя определить, работает ли услуга. Общие правила ОС и дополнительные источники отмечены отдельно.",
                "The profiles do not specify a value for the main settings. They cannot tell you whether the service works. OS defaults and other sources are listed separately."),
            ("Только профили выбранной прошивки. Встроенные файлы в это число не входят.",
                "Only profiles in the selected firmware. Bundled files are counted separately."),
            ("Выбрать модель и версию ОС",
                "Choose a model and OS version"),
            ("Для сборок без каталога откройте «Загрузки» и выберите нужную версию ОС.",
                "If a build has no catalog, open Downloads and select the OS version you need."),
            ("Из комплекта",
                "Bundled"),
            ("Комплект CarrierPrism",
                "Included with CarrierPrism"),
            ("Комплект уже изменился. Обновите хранилище.",
                "The package set has changed. Refresh Storage."),
            ("Комплектный пакет.",
                "This package comes with the app."),
            ("Проверенный пакет на ПК.",
                "This package was verified on this PC."),
            ("Проверьте комплект",
                "Check the included files"),
            ("Скопировать ссылку на источник ·",
                "Copy source link ·"),
            ("Эта версия доступна для изучения. Добавление в план недоступно.",
                "You can inspect this version, but you cannot add it to the plan."),
            ("Это общий пакет. По нему нельзя подтвердить профиль конкретного оператора. Установка недоступна.",
                "This generic package does not identify a specific carrier profile. It cannot be installed."),
            ("Это пакет для передачи данных. Параметры голоса в файле не означают, что iPad умеет звонить через собственную SIM.",
                "This package is for mobile data. Voice settings in the file do not mean the iPad can make calls using its own SIM."),
            ("Каталог Apple",
                "Apple catalog"),
            ("(в файле записано текстом).",
                "(stored as text in the file)."),
            ("(версия не определена)",
                "(version unknown)"),
            ("Оператор не определён",
                "Carrier unknown"),
            ("Не определён (нет данных каталога)",
                "Unknown (no catalog data)"),
            ("Выберите скачанные профили одной сборки.",
                "Select downloaded profiles from a single build."),
            ("Выберите скачанные профили.",
                "Select downloaded profiles."),
            ("Выберите скачанный пакет.",
                "Select a downloaded package."),
            ("Выберите скачанный профиль",
                "Select a downloaded profile"),
            ("Ещё не скачаны. Ошибки указаны отдельно.",
                "These packages have not been downloaded yet. Errors are listed separately."),
            ("Из каталога Apple · файл не загружен",
                "Apple catalog · file not downloaded"),
            ("Каталог закрыт. Чтобы скачать пакет, откройте «Загрузки» или подключите устройство.",
                "The catalog is closed. To download a package, open Downloads or connect your device."),
            ("Можно скачать один пакет или отметить несколько. Настройки устройства останутся прежними.",
                "Download a single package or select several. Your device settings will stay the same."),
            ("Не удалось однозначно определить скачанный профиль.",
                "Could not uniquely identify the downloaded profile."),
            ("Нет скачанных профилей",
                "No downloaded profiles"),
            ("Отменено. Ранее сохранённые пакеты остаются в кеше.",
                "Canceled. Previously saved packages remain in the cache."),
            ("Отменено; телефон не изменён.",
                "Canceled. No changes were made to your phone."),
            ("Ошибка проверки",
                "Verification error"),
            ("Пакет не загружен",
                "Package not downloaded"),
            ("Пакет не загружен.",
                "Package not downloaded."),
            ("Пакеты с ошибками проверки или загрузки",
                "Packages that failed verification or download"),
            ("Проверено на ПК · скачано",
                "Verified on this PC · downloaded"),
            ("Проверка отменена.",
                "Check canceled."),
            ("Профиль не загружен.",
                "Profile not downloaded."),
            ("Скачанных пакетов нет. После ремонта остались прежние папки. Программа не использует и не очищает их.",
                "No packages have been downloaded. Old folders remain after the repair. CarrierPrism neither uses nor clears them."),
            ("Скачать без USB",
                "Download without USB"),
            ("Скачать в кеш только пакеты с подтверждёнными подписями",
                "Cache only packages with verified signatures"),
            ("Скачать выбранные",
                "Download selected"),
            ("Скачать доступные",
                "Download available"),
            ("Скачать и проверить только",
                "Download and verify only"),
            ("Скачать и сравнить",
                "Download and compare"),
            ("Скачать только",
                "Download only"),
            ("Список изменился. Выберите скачанные профили заново.",
                "The list has changed. Select the downloaded profiles again."),
            ("Текущая операция остановится. Уже скачанные и проверенные пакеты останутся на компьютере.",
                "This will stop the current operation. Packages already downloaded and verified will remain on this PC."),
            ("Текущий пакет может успеть сохраниться. Скачанные файлы останутся на компьютере.",
                "The current package may finish saving. Files already downloaded will remain on this PC."),
            ("Чтение отменено до загрузки каталога.",
                "Reading was canceled before the catalog download."),
            ("Чтение устройства по USB отменено.",
                "Reading the device over USB was canceled."),
            ("в каталоге   ·   Скачано",
                "in catalog   ·   Downloaded"),
            ("ещё не скачан. Для сравнения сохраните его на компьютере.",
                "has not been downloaded yet. Save it on this PC to compare it."),
            (": скачиваю оригинальный пакет с Apple CDN…",
                ": downloading the original package from Apple’s CDN…"),
            ("Вы выбрали «Не доверять». Можно скачивать и сравнивать профили без USB. Для новой попытки подключите устройство заново или нажмите «Повторить».",
                "You selected “Don’t Trust”. You can still download and compare profiles without USB. To try again, reconnect your device or select Retry."),
            ("Достигнут предел исключений автозагрузки. Скачивайте профили вручную.",
                "You have reached the limit for automatic download exclusions. Download profiles manually."),
            ("Здесь видны файлы на диске. Откройте сборку, чтобы проверить пакеты и их подписи.",
                "These files are on disk. Open the build to check its packages and their signatures."),
            ("На диске недостаточно места. Освободите место и проверьте журнал перед повторной попыткой.",
                "There is not enough disk space. Free up some space and check the log before trying again."),
            ("На диске. Ожидают итоговой сверки —",
                "On disk. Awaiting final verification —"),
            ("Не все пакеты загружены",
                "Some packages are still missing"),
            ("Не загружен",
                "Not downloaded"),
            ("Программа скачает пакеты и проверит подписи.",
                "CarrierPrism will download the packages and verify their signatures."),
            ("Скачивайте и сравнивайте профили операторов для своей модели и версии системы. Файлы останутся на этом компьютере.",
                "Download and compare carrier profiles for your model and OS version. Files stay on this PC."),
            ("Скачивание и проверка варианта",
                "Downloading and verifying variant"),
            ("Файлы пакета не прошли повторную проверку на диске. Скачайте пакет ещё раз.",
                "The package files on disk failed a second check. Download the package again."),
            ("Чтение сведений и скачивание пакетов безопасны для настроек SIM. Любое изменение на устройстве нужно подтвердить отдельно.",
                "Reading device information and downloading packages leave your SIM settings unchanged. Each change to your device requires separate confirmation."),
            ("Чтобы скачивать новые версии профилей, включите автоматическую проверку. Ранее выбранное значение сохраняется.",
                "Turn on automatic checks to download newer profile versions. Your previous selection is saved."),
            ("Скачано",
                "Saved"),
            ("Проверено других профилей — 3 из 7. Учтены только прочитанные файлы с однозначным источником.",
                "Other profiles checked: 3 of 7. Only readable files with a known source count."),
            ("Учтены только прочитанные файлы с однозначным источником.",
                "Only readable files with a known source count."),
            ("На устройстве может быть установлена другая версия ОС.",
                "Your device may run a different OS version."),
            ("MTN_cy 72.0 · из комплекта. При подготовке выпуска файлы совпали с пакетом из iOS 27.0 (24A437) для этой модели. На устройстве может быть установлена другая версия ОС.",
                "CarrierPrism includes MTN_cy 72.0. At build time, the files matched the package from iOS 27.0 (24A437) for this model. Your device may run a different OS version."),
            ("При подготовке выпуска файлы совпали с пакетом из iOS 27.0 (24A437) для этой модели.",
                "At build time, the files matched the package from iOS 27.0 (24A437) for this model."),
            ("Сборка iOS",
                "iOS build"),
            ("Сборка iPadOS",
                "iPadOS build"),
            ("Комплект CarrierPrism · 72.0\nКаталог Apple · 74.5.1",
                "Included with CarrierPrism · 72.0\nApple catalog · 74.5.1"),
            ("Каталог прошивки недоступен",
                "Firmware catalog unavailable"),
            ("Можно просмотреть встроенные профили. Для изменений нужен каталог этой сборки.",
                "You can view included profiles. Changes require the catalog for this build."),
            ("Открыть комплект",
                "View included profiles"),
            ("Откройте «Комплект», чтобы посмотреть встроенные профили. Для изменений нужен каталог этой сборки.",
                "Open Included to view bundled profiles. Changes require the catalog for this build."),
            ("Каталог системы не получен. Встроенные профили доступны в разделе «Комплект».",
                "The OS catalog is unavailable. Open Included to see bundled profiles."),
            ("Источник профиля",
                "Profile source"),
            ("Профили прошивки и комплекта хранятся отдельно. «Все» показывает файлы выбранной прошивки, «Комплект» — встроенные файлы программы.",
                "Firmware profiles and included profiles are stored separately. All shows profiles in the selected firmware. Included shows profiles that come with the app."),
            ("Для сравнения в комплекте нужны два профиля с прочитанными параметрами.",
                "To compare included profiles, two files with readable settings are required."),
            ("К прошивке",
                "Back to firmware"),
            ("Вернуться к профилям выбранной прошивки",
                "Return to profiles in the selected firmware"),
            ("В каталоге 680   ·   На компьютере 3",
                "In catalog 680   ·   On this PC 3"),
            ("680 в каталоге   ·   Скачано 3   ·   Осталось 676   ·   Ошибок 1",
                "680 in catalog   ·   Saved 3   ·   Remaining 676   ·   Errors 1"),
            ("Профили Apple для выбранной модели и сборки ОС",
                "Apple profiles for the selected model and OS build"),
            ("Комплект  ·  1 из 2",
                "Included  ·  1 of 2"),
            ("В комплекте совпадений нет. Измените запрос или сбросьте фильтры.",
                "No included profiles match. Change the search or reset the filters."),
            ("В этом источнике нет комплектных профилей. Выберите Apple.",
                "This source has no included profiles. Select Apple."),
            ("Открыть в комплекте",
                "View in Included"),
            ("Сведения о выбранном профиле",
                "View details for the selected profile"),
            ("Автономно · только с ПК",
                "Offline · Local files only"),
            ("В «Хранилище» можно выбрать сохранённую сборку.",
                "Select a saved build in Storage."),
            ("Для загрузки нужен интернет.",
                "Connect to the internet to download files."),
            ("Введите название оператора или страну. Звонки описаны в примерах для iPhone.",
                "Enter a carrier name or country. See the iPhone examples for calling features."),
        };
        foreach(var label in safetyLabels)
            Lab.Require(Locale.Display(label.Ru)==label.En,"accurate operation status and network names in English: "+label.En);
        foreach(Section section in Sections.Keys)
        {
            Navigate(section);
            await wait(235);
            readings["en-"+section]=Visible(stage).Where(t=>t.Length!=0).Distinct().ToArray();
            await shot("locale-en-"+section,1);
        }
        File.WriteAllText(Path.Combine(folder,"locale-ui.json"),JsonSerializer.Serialize(readings));
        Lab.Require(Sections.Keys.All(k=>navLabels[k].Text==Locale.Display(Sections[k].Label)),"all navigation labels translated");
        Navigate(Section.Profiles);
        await wait(200);
        profiles.Filter(ProfileFilter.All);
        profiles.QueryBox.Text="MTN_cy";
        await wait(430);
        var target=profiles.Model.View.Cast<ProfileRow>().Single(r=>r.Name=="MTN_cy"&&r.Data.Source=="apple");
        profiles.Select(target);
        await wait(130);
        foreach(var code in new[]{"ru","en"})
        {
            Locale.SetLanguage(code);
            await wait(180);
            click(profiles.LabFilter);
            await wait(145);
            Lab.Require(profiles.FilterMenuOpen&&profiles.LabMenu!.Child.IsVisible,"visible filters "+code);
            if(code=="en")
                File.WriteAllText(Path.Combine(folder,"locale-filters.json"),JsonSerializer.Serialize(Visible(profiles.LabMenu!.Child)));
            click(profiles.LabFilter);
            await wait(95);
            Lab.Require(!profiles.FilterMenuOpen&&profiles.Model.Filter==ProfileFilter.All&&profiles.Model.Search=="MTN_cy"&&
                profiles.QueryBox.Text=="MTN_cy"&&ReferenceEquals(target,profiles.Selected),"filter, search and selected identity "+code);
        }
        var dialogText=Ui.Text("Проверить файлы");
        var dismiss=Ui.Btn("Закрыть",sheet.Dismiss);
        sheet.ShowContent("Сведения о профиле",Ui.Stack(dialogText),[dismiss],focus:dismiss);
        await wait(240);
        Lab.Require(sheet.Active&&dialogText.Text=="Verify files"&&Visible(sheet).Contains("Close"),"localized popup actions");
        dialogText.Text="Проверить обновления";
        await wait(140);
        Lab.Require(dialogText.Text=="Check for updates","localized late popup change");
        click(dismiss);
        await wait(200);
        Lab.Require(!sheet.Active&&profiles.Model.Search=="MTN_cy","popup dismiss preserves search");
        Lab.Require(Locale.Display("internet · редактируется")=="internet · editable"&&
            Locale.Display("Профили  ·  7 из 9")=="Profiles  ·  7 of 9"&&
            Locale.Display(@"C:\Папка\Профили\MTN_cy") == @"C:\Папка\Профили\MTN_cy",
            "literal APN, counters and file identities");
        Navigate(Section.Settings);
        await wait(220);
        var input=Ui.Hint(new TextBox{Text="Сеть",Width=110,Height=30},"Настройки");
        var bound=new TextBlock();
        bound.SetBinding(TextBlock.TextProperty,new Binding("Text"){Source=input,Mode=BindingMode.OneWay});
        var preserve=new TextBlock{Text="Настройки"};
        Locale.Preserve(preserve);
        var sample=new StackPanel{Opacity=0,IsHitTestVisible=false};
        sample.Children.Add(input);sample.Children.Add(bound);sample.Children.Add(preserve);
        stage.Children.Add(sample);
        await wait(120);
        input.Text="Профили";
        await wait(120);
        Lab.Require(bound.Text=="Profiles"&&input.Text=="Профили"&&preserve.Text=="Настройки"&&
            input.ToolTip is TextBlock{Text:"Settings"}&&System.Windows.Automation.AutomationProperties.GetHelpText(input)=="Settings"&&
            BindingOperations.IsDataBound(bound,TextBlock.TextProperty),"late text, binding and protected source");
        click(languageRu);
        await wait(250);
        Lab.Require(!Locale.English&&preferences.Language=="ru"&&pageHeading.Text=="Настройки"&&bound.Text=="Профили"&&
            input.ToolTip is TextBlock{Text:"Настройки"},
            "Russian selection and binding restoration");
        foreach(var label in safetyLabels)
            Lab.Require(Locale.Display(label.Ru)==label.Ru,"original operation status when switching back to Russian");
        stage.Children.Remove(sample);
        await shot("locale-ru",1);
        await LocaleSourceLens();

        async Task LocaleSourceLens()
        {
            const string query="MTN_cy";
            var before=plan.ToArray();
            void Check(bool ok,string detail)=>Lab.Require(ok,"locale source lens: "+detail);
            async Task Language(bool en)
            {
                Locale.SetLanguage(en?"en":"ru");
                await wait(160);
                Check(Locale.English==en,"requested language");
            }
            void ButtonText(ActionButton button,string title,string hint)
            {
                Check(button.IsVisible&&button.IsEnabled&&Visible(button).Contains(title)&&
                    AutomationProperties.GetName(button)==title&&AutomationProperties.GetHelpText(button)==hint&&
                    button.ToolTip is TextBlock tip&&tip.Text==hint,"caption, tooltip and accessible text for "+title);
            }
            Navigate(Section.Downloads);downloads.Reset();await wait(160);
            var model=downloads.Model;
            var release=model.Target??throw new InvalidOperationException("Missing local catalog in locale fixture");
            var apple=model.Rows.Single(r=>r.Name==query&&r.Data.Source=="apple");
            var kit=model.Rows.Single(r=>r.Name==query&&r.Data.Source=="app");
            Check(apple.Version!=kit.Version&&kit.Version=="72.0","two separate MTN versions");
            downloads.QueryBox.Text=query;downloads.Filter(ProfileFilter.All);await wait(145);
            var tile=bins.Children.OfType<ActionButton>().Single(b=>b.Tag is ProfileFilter f&&f==ProfileFilter.Included);
            void DownloadRow(bool included,bool en)
            {
                var row=included?kit:apple;
                Check(Locale.English==en&&release.Same(SelectedTarget)&&release.Same(model.Target)&&
                    downloads.QueryBox.Text==query&&model.Search==query&&model.InKit==included&&
                    model.Filter==(included?ProfileFilter.Included:ProfileFilter.All)&&model.View.Count==1&&
                    model.View.Cast<ProfileRow>().Single()==row&&downloads.Selected==row&&row.Bundled==included,
                    "download origin and selected version "+row.Version);
                var text=Visible(downloads.List).ToArray();
                Check(text.Any(t=>t.Contains(row.Version))&&!text.Any(t=>t.Contains(included?apple.Version:kit.Version)),
                    "only the requested version is rendered");
                Check(showCatalog.IsVisible==included&&kitDetails.IsVisible==included&&getDetails.IsVisible!=included,
                    "actions match the source");
                string details=en?"View details for the selected profile":"Сведения о выбранном профиле";
                if(included)
                {
                    ButtonText(kitDetails,en?"Details":"Сведения",details);
                    ButtonText(showCatalog,en?"Back to firmware":"К прошивке",
                        en?"Return to profiles in the selected firmware":"Вернуться к профилям выбранной прошивки");
                    Check(!getAll.IsVisible&&!getMarked.IsVisible&&!getMarked.IsEnabled,"no hidden Apple download");
                }
                else Check(getDetails.IsEnabled&&AutomationProperties.GetName(getDetails)==details&&
                    AutomationProperties.GetHelpText(getDetails).StartsWith(details,StringComparison.Ordinal),"Apple details");
            }
            await Language(true);DownloadRow(false,true);
            Check(tile.IsVisible&&tile.IsEnabled,"included selector");
            click(tile);await wait(150);DownloadRow(true,true);
            await Language(false);DownloadRow(true,false);
            await Language(true);DownloadRow(true,true);
            click(kitDetails);await wait(155);
            Check(sheet.Active&&Visible(sheet).Contains("Profile source"),"details for the selected included file");
            sheet.Dismiss();await wait(125);
            click(showCatalog);await wait(155);DownloadRow(false,true);
            await Language(false);DownloadRow(false,false);

            Navigate(Section.Library);await wait(150);BookShowList();
            if(bookPackages)click(bookNetworks);
            click(bookFiles);await wait(100);
            var example=bookSource.Items.OfType<BookSource>().Single(s=>!s.Snapshot&&!s.Archive&&s.Pane==null&&
                s.Set.Target.Product=="iPhone18,1"&&s.Set.Target.Build=="24B156"&&
                Handbook.Examples.Snapshots.Any(x=>ReferenceEquals(x,s.Set)));
            bookSource.SelectedItem=example;await wait(130);
            bookQuery.Text=query;await wait(155);
            void GuideRow(bool included,bool en)
            {
                string id=included?"MTN_cy@72.0@kit":"MTN_cy@73.0";
                string counter=included?(en?"Included  ·  1 of 2":"Комплект  ·  1 из 2"):
                    (en?"Profiles  ·  1 of 679":"Профили  ·  1 из 679");
                Check(Locale.English==en&&bookPackages&&bookKits==included&&bookQuery.Text==query&&
                    BookSet.Target.Same(example.Set.Target)&&bookRows.Count==1&&bookRows[0].Id==id&&bookKey==id&&
                    BookView.Selected(id) is {} selected&&selected.Bundled==included&&bookTotal.Text==counter,
                    "guide source, query, counter and exact version "+id);
                Check(bookAppleTab.IsVisible&&bookKitTab.IsVisible&&AutomationProperties.GetName(bookAppleTab)=="Apple"&&
                    AutomationProperties.GetName(bookKitTab)==(en?"Included":"Комплект"),"guide source buttons");
            }
            GuideRow(false,false);await Language(true);GuideRow(false,true);
            click(bookKitTab);await wait(145);GuideRow(true,true);
            await Language(false);GuideRow(true,false);
            click(bookAppleTab);await wait(145);GuideRow(false,false);
            Check(!busy&&!writing&&!sheet.Active&&plan.SequenceEqual(before)&&!Locale.English&&preferences.Language=="ru",
                "read-only navigation, plan and initial language");
            Navigate(Section.Settings);await wait(120);
            Lab.Log("Locale source lens: Apple and included versions separated in Downloads and Guide, RU/EN restored");
        }
    }
}
#endif
