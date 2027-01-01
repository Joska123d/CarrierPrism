<p align="center"><a href="README.md">Русский</a> · <strong>English</strong></p>

<p align="center">
  <img src="docs/portable/Cover.en.svg" width="100%" alt="CarrierPrism 8.14.1. Compare carrier profiles for iPhone and iPad on Windows 10 and 11 x64." />
</p>

<h1 align="center">CarrierPrism 8.14.1</h1>
<p align="center"><b>Compare carrier settings for each SIM before you change profiles</b><br>Windows 10 and 11 x64 · Portable · English and Russian</p>
<p align="center">
  <a href="https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.1/CarrierPrism-8.14.1-Portable-Windows-x64.zip"><b>Download from GitHub · Windows x64</b></a>
  &nbsp; · &nbsp; <a href="https://github.com/Joska123d/CarrierPrism/releases/tag/v8.14.1">Release files</a>
  &nbsp; · &nbsp; <a href="#faq">FAQ</a>
  &nbsp; · &nbsp; <a href="#network">Offline use</a>
  &nbsp; · &nbsp; <a href="#upgrade">Upgrading</a>
  &nbsp; · &nbsp; <a href="CHANGELOG.md">Changelog</a>
  &nbsp; · &nbsp; <a href="docs/portable/Downloads.md">Past releases</a>
  &nbsp; · &nbsp; <a href="https://4pda.to/forum/index.php?showtopic=1131653">4PDA</a>
</p>

**Before downloading**, check that both your processor and Windows support x64. The ZIP includes .NET 10 and Python. Since CarrierPrism 8.10.0, the bundled .NET runtime works without SSE4.2. [Troubleshoot startup](docs/portable/Windows.md#если-окно-программы-не-открывается)

**Just comparing profiles?** Use [CarrierPrism Cross for Linux and Windows](https://github.com/Joska123d/CarrierPrism/releases/tag/cross-v8.14.1) or [download the offline browser guide](https://github.com/Joska123d/CarrierPrism/releases/download/cross-v8.14.1/CarrierPrism-Cross-8.14.1-Guide.zip). You can compare profiles without connecting a device. For installation and recovery over USB, use the main Windows x64 app above.

**Want Wi-Fi Calling and a working hotspot?** Compare up to three catalog profiles without connecting a phone. Open a row to see whether a setting comes from the carrier, the device model or a regional rule in iOS. To compare alternatives with the profile reported for your SIM, connect your iPhone and open **Wizard**.

[First run](#first-run) · [Device support](#compatibility) · [Carrier guide](docs/portable/Operators.md) · [Windows guide](docs/portable/Windows.md) · [Recovery](docs/portable/Recovery.md#english)

**Switch to English** under **Настройки → Язык интерфейса → English**. [See the language selector](docs/portable/screens8141/LanguageEN.png). Some linked guides and detailed examples are in Russian.

> <img src="docs/portable/caution.svg" alt="" width="18" height="18" align="absmiddle"> **You make changes to your iPhone or iPad at your own risk.** The author is not responsible for any consequences.

## What’s new in 8.14.1

**Did SIM 2 really change?** A carrier profile listed as **73.0** in one reading and **73.0.0** in the next no longer triggers a version warning on its own. Files can still change under the same version. To compare files, both snapshots need details from verified packages on your PC.

- **Choose three profiles.** Try the t2 card in the iPhone guide. Select **Compare three profiles → Choose three → Clear all**. Select three profiles in order, then choose **Apply**. The first is the baseline. You can omit the stock profile if the card offers three alternatives.
- **Profile recovery.** If the saved version is 73.0, CarrierPrism will no longer replace the recovery package with 72.0 or 73.0.0 from the catalog. A new copy must match the profile name, version and device. An iPhone can also use a newer copy of that profile previously verified for the same SIM and iOS build. On iPad, the app checks that the file matches the model, hardware board and iPadOS build even when the original profile is already active.
- **Profiles for the selected build.** In Profiles and Downloads, **All** lists only Apple packages for the selected model and OS build. Select **Included** to see the bundled profiles available for your device. This option only appears if there are matching profiles. Downloading a package leaves your SIM settings unchanged.
- **Compare releases.** Open **OS releases → Compare releases → My profiles**. If only one release provides a setting, a dash marks the missing value. On iPad the view focuses on mobile data.
- **SIM history.** If another copy of CarrierPrism has changed the history file, the app stops the save. Reopen SIM history and check the latest entries before trying again.
- **English messages.** Copy a comparison as text or as a table in your selected language. The app now makes it clear when a deletion was canceled or a package was never sent. The Beeline WiFiCall label includes the carrier name. In narrow windows, the OS build label and the Saved count now fit without clipping.
- **Rollback.** Before you confirm a rollback, the message identifies the SIM that needs a reset and tells you when to unlock your iPhone. If the reset was already confirmed, you see the remaining step.
- **iPad search.** Both “iPad Pro 12.9” and “iPad Pro 12,9” now find the 2018 models too. To find a specific storage option, try “iPad Pro 12.9″ (2018) Up to 512 GB”.
- **Build search.** A mistyped code such as **24C6/9** no longer matches **iOS 27.3 (24C69)**.
- **Support summary.** If the result after a restart is uncertain, unlock the device and read both lines via USB before considering another change.

[Changes since 8.14.0, 8.13.1 and the previews](docs/portable/Comparison.md#upgrade8141) · [Version history](CHANGELOG.md)

<details>
<summary><b>Try it with t2 · compare Wi-Fi Calling settings in three profiles without connecting an iPhone</b></summary>

1. Open **Profile guide → Carriers → t2** and choose the **iPhone 17 Pro · iOS 27.3 (24C69)** example.
2. Select **Compare three profiles → Choose three → Clear all**. Select **Vodafone_hu**, **MTN_cy** and **Magticom_ge**, in that order.
3. Select **Apply → VoWiFi**. Turn off **Differences only** to see all six rows. The first profile serves as the reference for the other two.

This example compares files and leaves your SIM unchanged. [t2’s Moscow help page](https://msk.t2.ru/help/article/vowifi-technology) says t2 does not support Wi-Fi Calling on iPhone. A visible switch does not confirm that calls use Wi-Fi.

[Screenshots in Russian · Select profiles](docs/portable/screens8141/Choice.png) · [View the comparison](docs/portable/screens8141/ChoiceResult.png) · [How the MTN_cy version varies by build](docs/portable/Operators.md#twoversions)

</details>

<details>
<summary><b>Compare SIM history, releases and files</b></summary>

Sample data. Select a screenshot to open it at full size.

**Two dates in SIM history**

[![Two dates in SIM history · CarrierPrism 8.14.1](docs/portable/screens8141/SnapshotHistoryEN.png)](docs/portable/screens8141/SnapshotHistoryEN.png)

**My profiles after comparing releases**

[![My profiles after comparing releases · CarrierPrism 8.14.1](docs/portable/screens8141/MyProfilesEN.png)](docs/portable/screens8141/MyProfilesEN.png)

**Changed package files**

[![Changed package files · CarrierPrism 8.14.1](docs/portable/screens8141/PackageChangesEN.png)](docs/portable/screens8141/PackageChangesEN.png)

**Reviewing a summary for 4PDA**

[![Reviewing a summary for 4PDA · CarrierPrism 8.14.1](docs/portable/screens8141/SafeSummaryEN.png)](docs/portable/screens8141/SafeSummaryEN.png)

**Exporting a reference set for Cross**

Export your selected examples to a CPRX file. Open it under Profiles → Reference… in [Cross](https://github.com/Joska123d/CarrierPrism/blob/cross-v8.14.1/README.en.md) and review the contents before applying. This leaves profiles on your device untouched.

[![Exporting a reference set for Cross · CarrierPrism 8.14.1](docs/portable/screens8141/ExportCrossEN.png)](docs/portable/screens8141/ExportCrossEN.png)

</details>

<a id="faq"></a>

## Frequently asked questions (FAQ)

Press **Ctrl + F1** or open **About → Frequently asked questions (FAQ)**. You can search all 20 answers offline in English or Russian.

[![Search the FAQ · CarrierPrism 8.14.1](docs/portable/screens8141/FaqEN.png)](docs/portable/screens8141/FaqEN.png)

<details>
<summary><b>Can I compare profiles without a phone?</b></summary>

Yes. Open Profile guide to compare examples. In Downloads, choose the model and OS version to save a package on your PC. Browsing and downloading leave the device unchanged.

</details>

<details>
<summary><b>What should I save before changing a profile?</b></summary>

Back up the device. In Recovery, check that you have the original package for the correct line. Use SIM history to save a snapshot for comparison. Close the app and copy its entire folder, including Data. A snapshot alone cannot restore a profile.

</details>

<details>
<summary><b>USB disconnected. Should I write again?</b></summary>

Unlock the device and read it again first. Compare each SIM with the plan and the previous snapshot. If the result is still uncertain, avoid repeating the write. Copy a summary from Log for troubleshooting.

</details>

<details>
<summary><b>Can I remove an old AirLift or CarrierSIM assignment?</b></summary>

Open Recovery → Check assignments. A CarrierSIM report is historical. Read the device to check the current profile. An IPCC reset does not confirm that an AirLift rule has been removed. Do not repeat the reset to test it.

</details>

<details>
<summary><b>Why is my iPhone or iPad missing over USB?</b></summary>

Connect one unlocked device with a data cable. Trust your own computer when prompted. Check whether Apple Devices or iTunes can see it, then open USB diagnostics. The Apple Mobile Device service is required.

</details>

<details>
<summary><b>Does a profile guarantee Wi-Fi Calling, VoLTE or 5G?</b></summary>

No. The profile describes settings. Availability also depends on the device, network and services enabled for the line. For Wi-Fi Calling, check the label on that line in Control Center. The Wi-Fi icon alone only shows a network connection.

</details>

**[Browse all 20 answers](docs/portable/FAQ.en.md)** · [Recovery](docs/portable/Recovery.md#english) · [Upgrading](#upgrade)

If only one SIM was identified, check which line the reading belongs to. When the catalog is unavailable, the summary shows the USB reading and leaves the match unconfirmed. [Review the result](docs/portable/Recovery.md#english)

<a id="network"></a>
<a id="updates-and-offline-use"></a>

## Internet access and USB

**Lost your internet connection?** CarrierPrism switches to the local guide and cache within a few seconds. You can still compare profiles and read the device over USB. Online features return when Windows detects a connection again.

Select the status at the top of the window or open **Settings → Internet connection**. Leave **Offline mode** off for automatic switching.

| Connection status | What happens in CarrierPrism |
|---|---|
| **Online** | Windows reports internet access. You can check for OS releases and download packages. |
| **Offline** · connection lost | CarrierPrism uses the local guide and cache. Check the queue when the connection returns. |
| **Offline** · manual | The app stays offline until you turn the setting off. USB remains available, even after restarting the app. |
| **Files only** | Starting the app with `--offline` disables both internet access and USB for this session. |

<a href="docs/portable/screens8141/NetworkAutoEN.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/portable/screens8141/NetworkAutoDarkEN.png">
    <img src="docs/portable/screens8141/NetworkAutoEN.png" alt="CarrierPrism 8.14.1 connection settings with automatic switching enabled" width="100%">
  </picture>
</a>

<details>
<summary><b>How to stay offline and keep USB available</b></summary>

Turn on **Offline mode** as shown below in the Russian interface. CarrierPrism remembers your choice when the network returns. Turn it off to resume online checks and downloads. If you see **Files only**, restart the app without the command-line option.

[![Offline mode switched on manually in the Russian interface, dark theme](docs/portable/screens8141/NetworkManual.png)](docs/portable/screens8141/NetworkManual.png)

[Offline features and resuming a download](docs/portable/Windows.md#network)

</details>

[Find an OS build](docs/portable/screens8141/BuildsEN.png) · [Look up a term](docs/portable/screens8141/GlossaryEN.png)

## Choosing a profile

Open **Wizard** and choose what matters for each line. For example, you might want Wi-Fi calling and SMS on SIM 1 and Personal Hotspot on SIM 2. Compare the suggested profiles with the current one. Check each service on your own network before relying on it.

<a href="docs/portable/screens8141/WizardEN.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/portable/screens8141/WizardDarkEN.png">
    <img src="docs/portable/screens8141/WizardEN.png" alt="CarrierPrism 8.14.1 Wizard with two example lines" width="100%">
  </picture>
</a>

<details>
<summary><b>Compare profiles without connecting an iPhone or iPad</b></summary>

Press **Ctrl + G** to open **Profile guide**. Try a sample device in the list shown below, or select **All models** to choose a device and OS release from the full archive. The archive covers 751 Apple catalogs for 65 hardware variants. Browsing it leaves your selection in **Downloads** and your installation plan unchanged.

[![Sample iPhone and iPad models and OS builds in the profile guide](docs/portable/screens8141/ExamplesEN.png)](docs/portable/screens8141/ExamplesEN.png)

[Open the full archive picker in Russian](docs/portable/screens8141/Archive.png)

Open **Explanations → Search the archive** in the profile card. In this Russian-language example, the MegaFon profile has no explicit rule for SMS over IMS on Wi-Fi. You can see which other profiles in that build include one. Only a test on your line can confirm that messages arrive.

[![Looking for an SMS over IMS setting in other profiles from the same build](docs/portable/screens8141/Search.png)](docs/portable/screens8141/Search.png)

[See how hardware limits affect iPad Air 4](docs/portable/screens8141/Tablet.png)

</details>

<details>
<summary><b>Why t2 lists different APNs</b></summary>

An access point name (APN) tells your device how to connect to the mobile data network. If both mobile data and Personal Hotspot work, keep your current settings.

| Source | APN |
| --- | --- |
| Tele2_ru 73.0 on iPhone 17 Pro with iOS 27.2.1 (24B156) | `internet.tele2.ru` |
| Manual setup for [iPhone data](https://msk.t2.ru/help/article/ios-setup) and [Personal Hotspot](https://msk.t2.ru/help/article/iphone14-tethering-setup) in t2’s Moscow guide | `internet` |
| t2’s advice if [data stops working while roaming](https://msk.t2.ru/help/article/no-internet) | `internet.t2.ru` |

Follow any instructions t2 gives you for your particular line. Viewing a profile leaves your device settings unchanged.

</details>

<details>
<summary><b>Number transfers, SMS tests and recovery files</b></summary>

**These CarrierPrism 8.14.1 examples use sample data.** The number transfer and SMS examples are in Russian. The connection status and test results describe the example devices.

[![Checks for a temporary t2 SIM while your number is being transferred](docs/portable/screens8141/Port.png)](docs/portable/screens8141/Port.png)

[![Outgoing SMS failed and the incoming message arrived only after cellular service returned](docs/portable/screens8141/SMS.png)](docs/portable/screens8141/SMS.png)

Open **Recovery → Verify files** before applying a change. Check each line separately. [Example of recovery files for two lines in Russian](docs/portable/screens8141/Return.png)

[![Recovery shows both SIMs and the Verify files button](docs/portable/screens8141/RecoveryEN.png)](docs/portable/screens8141/RecoveryEN.png)

[Compact dark theme](docs/portable/screens8141/Compact.png) · [t2 profile guide](docs/portable/screens8141/GuideEN.png) · [Three profiles side by side](docs/portable/screens8141/T2.png) · [Source of a setting](docs/portable/screens8141/Source.png)

</details>

## First run

1. Extract the entire ZIP into a writable folder on a local drive. Keep **CarrierPrism.exe**, **README.txt** and **Data** together. Run **CarrierPrism.exe**.
2. **Without a device**, browse **Profile guide** or open **Downloads** and choose a model and OS build. To find the build number on your device, open **Settings → General → About** and tap the software version. Downloads stay on your PC. [Choose a device in Downloads](docs/portable/screens8141/DevicesEN.png)
3. **To check your SIM or eSIM**, connect one unlocked device by USB and trust your PC. Windows needs the Apple driver and device service supplied with Apple Devices or iTunes. Open **Wizard**, choose a line and review the differences. If the services you need already work, keep the current profile.

> <img src="docs/portable/caution.svg" alt="" width="18" height="18" align="absmiddle"> **Before changing a profile**
>
> Back up the device and the app folder. Record your APN settings for mobile data, MMS and Personal Hotspot. Open **Recovery → Verify files** and check the recovery package for your line. After a restart, unlock the device and check each SIM. If the result is unclear, choose **Read via USB** and wait until you can confirm the result before making another change.

<a id="checking-an-existing-assignment"></a>

**Used another tool before?** Open **Recovery → Check assignments → Read via USB**. This compares the active profile with the catalog and any local record without changing the device. The profile name alone cannot identify the original tool. [Recovery after CarrierSIM or AirLift](docs/portable/Recovery.md#english) · [Two-line example](docs/portable/screens8141/AssignmentsEN.png)

<a id="carriersim-history"></a>

**Have a CarrierSIM history file?** Select **CarrierSIM history…** to read `plan.json`, `result.json` or `journal.json` locally. [What each file can tell you](docs/portable/Recovery.md#carriersim-history). An IPCC reset does not prove that an earlier AirLift rule was removed. [Why the old profile can return](docs/portable/Recovery.md#english)

**No window after launch?** [Download from GitHub · StartCheck for Windows](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.1/CarrierPrism-8.14.1-StartCheck-x64.zip). The helper checks the release executable and runs a self-test in a temporary folder without USB. [Step-by-step guide](docs/portable/Windows.md#если-окно-программы-не-открывается)

<a id="upgrade"></a>
<a id="upgrading"></a>

## Upgrade without losing your data

Close CarrierPrism and back up its folder. Extract the new ZIP separately. If your old folder contains **Data**, leave it in place and replace only **CarrierPrism.exe** and **README.txt**. This preserves saved profiles, preferences and recovery files. If there was no **Data** folder, run the app from the new folder and check your recovery options before writing to the device. You do not need to reinstall profiles on the device.

After a write, keep the latest **Data** folder. Restoring an older copy can discard recovery information. New rollback points require CarrierPrism 8.10.0 or later. [Upgrading from older versions](docs/portable/Windows.md#обновление-без-потери-данных)

The executable has no Authenticode publisher signature. Compare the ZIP’s SHA-256 checksum with [SHA256SUMS.txt on GitHub](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.1/SHA256SUMS.txt). CarrierPrism [checks Apple package signatures](docs/portable/Signatures.md) separately.

## Compatibility

| Platform | Compatibility notes |
|---|---|
| Windows 10 x64 | Target builds are 22H2 (19045) and Enterprise LTSC 2021 (19044). The Windows 10 interface was simulated on Windows 11. |
| Windows 11 x64 | Windows 11 styling starts with 21H2 (22000). Use a release that still receives updates. |
| iPhone | iPhone 12 series (A14 Bionic), iPhone SE (3rd generation, A15 Bionic) and newer supported models. iOS 18.0 or later, subject to the model’s minimum version. |
| iPad Wi-Fi + Cellular | iPadOS 18.0 or later. Starting with iPad 7 (A10 Fusion), mini 5 and Air 3 (A12 Bionic), 2018 11-inch and 12.9-inch Pro (A12X Bionic), and 13-inch Pro (M4). Wi-Fi-only models are excluded. |

[Models and minimum OS versions](docs/portable/Compatibility.md) · [iPad support](docs/portable/iPad.md) · [5G on iPad in Russia](docs/portable/5G-iPad.md) · [Download from GitHub · 65 device variants](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.1/CarrierPrism-8.14.1-Compatibility.html) · [Download from GitHub · iPhone and iPad profile guide](https://github.com/Joska123d/CarrierPrism/releases/download/v8.14.1/CarrierPrism-8.14.1-Guide.html)

Both HTML guides work offline in a browser. The carrier guide covers 13 networks in Russia and Belarus. **All profiles** includes 41 catalogs, with 37 for iPhone and four for iPad. Use the Windows app to search all 751 catalogs.

Calls, SMS, 5G and Personal Hotspot depend on the device, network, location and plan. A 5G option in Settings cannot confirm a live 5G connection. [Bands n1, n78 and n79](docs/portable/Compatibility.md#iphone)

## What CarrierPrism adds

This Windows fork began with [CarrierSelector 7.0.0](https://github.com/carrierselector/CarrierSelector/releases/tag/v7.0.0) by yvl86. Version 8.4.1 incorporated a fix from [CarrierSelector 7.0.1](https://github.com/carrierselector/CarrierSelector/releases/tag/v7.0.1). The project took the name CarrierPrism in 8.5.0.

| Feature | In CarrierPrism |
|---|---|
| **iPad Wi-Fi + Cellular** | Browse a separate iPadOS catalog. Compare mobile data, APN, hotspot and supported 5G settings. Applying a profile requires one recognized SIM or eSIM and the exact original package for the same iPadOS build. |
| **Guide for Russia and Belarus** | Explore 13 networks, choose priorities for each SIM and compare up to three profiles. [Reading a comparison](docs/portable/Operators.md#как-читать-сравнение) |
| **Change tracking** | Compare a profile across OS releases, take a snapshot before upgrading and check both lines after applying changes. |
| **Downloads** | Save one package, a selection or the full catalog. Select **Included** to view the bundled profiles separately. Resume a download or remove a downloaded profile from your PC. |

[Comparison with CarrierSelector 7.1.1](docs/portable/Comparison.md) · [Release history](CHANGELOG.md) · [Download archive](docs/portable/Downloads.md)

## Tests and limitations

This release was tested with simulated devices. Profile changes and restores were not tested on a physical iPhone or iPad. Assignment reset, updating an assigned package and rolling back that update are unavailable on iPad. A carrier profile cannot enable independent voice calls on an iPad’s own SIM.

**Online** describes the PC’s connection. A specific Apple server or service on your line may still be unavailable. The interface tests simulate changes to Windows connectivity. Check calls, messaging and Personal Hotspot on your own plan.

[8.14.1 test results](docs/portable/VERIFICATION.md#english) · [8.14.0 results](https://github.com/Joska123d/CarrierPrism/blob/v8.14.0/docs/portable/VERIFICATION.md) · [8.13.1](https://github.com/Joska123d/CarrierPrism/blob/v8.13.1/docs/portable/VERIFICATION.md) · [8.13.0](https://github.com/Joska123d/CarrierPrism/blob/v8.13.0/docs/portable/VERIFICATION.md) · [8.12.0](https://github.com/Joska123d/CarrierPrism/blob/v8.12.0/docs/portable/VERIFICATION.md) · [8.11.0](https://github.com/Joska123d/CarrierPrism/blob/v8.11.0/docs/portable/VERIFICATION.md) · [Build guide](windows/BUILD.md) · [Windows interface](windows/app) · [Engine](windows/engine) · [Tests](windows/qa) · [Startup helper](windows/startup) · [Signature checks](docs/portable/Signatures.md)

## Help and credits

Select **Copy summary** in the error window or open **Log** with **Ctrl + J**. Paste the summary in the [CarrierPrism discussion on 4PDA](https://4pda.to/forum/index.php?showtopic=1131653) and describe the last step before the error. Keep your **Data** folder, full logs and screenshots containing personal information private.

**yvl86** created [CarrierSelector](https://github.com/carrierselector/CarrierSelector). His [4PDA reference](https://4pda.to/forum/index.php?showtopic=1131658&view=findpost&p=145976834) helped shape the guide. Thanks to the forum community for field reports and examples of errors. Carrier names and logos belong to their respective owners.

[MIT license](ORIGINAL-LICENSE) · [Windows components](windows/COMPONENTS.md) · [Logo sources](windows/app/Assets/Notices/Operators.txt) · [Original documentation](https://github.com/carrierselector/CarrierSelector/blob/v7.1.1/README.md)
