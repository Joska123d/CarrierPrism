<p align="center"><a href="README.md">Русский</a> · <strong>English</strong></p>

<h1 align="center">CarrierPrism 8.13.0</h1>
<p align="center"><strong>Compare carrier settings for your iPhone or cellular iPad</strong><br>
Portable for Windows 10 and 11 x64 · English and Russian</p>

<p align="center">
  <a href="https://github.com/Joska123d/CarrierPrism/releases/download/v8.13.0/CarrierPrism-8.13.0-Portable-Windows-x64.zip"><strong>Download for Windows</strong></a>
  &nbsp; · &nbsp; <a href="https://github.com/Joska123d/CarrierPrism/releases/tag/v8.13.0">Release files</a>
  &nbsp; · &nbsp; <a href="#first-run">First run</a>
  &nbsp; · &nbsp; <a href="#upgrading">Upgrading</a>
</p>

Want Wi-Fi calling on one line and a working hotspot on both? Compare up to three carrier profiles side by side. Open a row to see where a setting comes from and how it varies by device, region or OS release. You can explore the built-in guide before connecting a phone.

**Switch to English** by opening **Настройки → Язык интерфейса → English**. The language changes immediately. You can switch back under **Settings → Interface language**.

[![CarrierPrism 8.13.0 settings in English, with the language selector and update controls](docs/portable/screens813/LanguageEN.png)](docs/portable/screens813/LanguageEN.png)

## What’s new in 8.13.0

- **English interface.** Change languages without restarting or leaving your current screen.
- **Check assignments.** Compare each SIM’s profile with the catalog and local history. You can also [read a CarrierSIM history file](#carriersim-history) without connecting a device.
- **Built-in glossary.** Press **Ctrl + D** or select the book icon to look up a term. When comparing profiles, expand a definition in place to keep your selections.
- **App updates.** CarrierPrism checks GitHub at startup and every six hours while open. A small notice appears when a new version of CarrierPrism is available. You choose when to download and install it.
- **Settings that fit your window.** Related controls sit side by side when there’s room and stack vertically in smaller windows. App updates and iOS or iPadOS release checks have separate controls.

## First run

1. Extract the entire ZIP into a writable folder on a local drive. Keep **CarrierPrism.exe**, **README.txt** and **Data** together. Run **CarrierPrism.exe**. The app includes .NET and Python.
2. Open **Profile guide → All models**. Choose your device and OS build to explore the offline archive. To find the build number on your device, open **Settings → General → About** and tap the software version.
3. Use **Downloads** to save one profile, a selection or the whole catalog to your PC. Downloading profiles leaves the device unchanged.
4. To check your own SIM or eSIM, connect one unlocked device by USB and trust your PC. Windows needs the Apple driver and device service supplied with Apple Devices or iTunes. Open **Wizard**, choose a line and review the differences.

> **Before changing a profile**, back up your device and the app folder. Record your APN settings for mobile data, MMS and Personal Hotspot. Check the files for your line in **Recovery**. After a restart, unlock the device and check both lines before trying another change.

Carrier settings can change which options appear. Whether calls, SMS, 5G or tethering actually work depends on your carrier, plan, hardware and location.

## Checking an existing assignment

Open **Recovery → Check assignments** to see the last profile name and version read for each SIM. Connect and unlock your device, then refresh over USB for a current reading. Compare it with the catalog and any local record in **Data**. On iPad you can compare profiles, but you cannot reset an assignment.

On a supported iPhone, selecting a single line only changes the checkboxes. To reset it, choose **Reset…** under **Reset assignment** and review the confirmation. Afterward, open **Check assignments → Read via USB** again and check both lines. If the same profile is still active, check the operation result. The profile name and version alone cannot identify the original tool or prove that a previous CarrierSIM or AirLift assignment was removed.

[Example in Russian](docs/portable/screens813/Assignments.png) · [More about the results in Russian](docs/portable/Windows.md#assignments)

### CarrierSIM history

Under **Recovery → Check assignments**, choose **CarrierSIM history…**. You can view one original [CarrierSIM](https://github.com/ios-bundles/CarrierSIM/blob/master/README.txt) file at a time without connecting a device.

| File | What it can tell you |
|---|---|
| `plan.json` | What was planned before a write or removal. It cannot confirm completion. |
| `result.json` | The recorded outcome. If the operation was rolled back, the listed packages refer to the earlier attempt. |
| `journal.json` | What happened during one stage. Completing a stage does not establish the final result. |

Choose a local file up to 128 KiB. Only supported formats are recognized. Archives, shortcuts and network paths are unsupported. CarrierPrism reads the file locally and hides package names outside the built-in guide. The summary cannot confirm the current assignment or authorize a write or reset.

## Compatibility

| Platform | Requirements |
|---|---|
| Windows | x64. Windows 10 22H2, Enterprise LTSC 2021 or Windows 11 |
| iPhone | Supported models starting with the iPhone 12 family and iPhone SE (3rd generation). iOS 18 or later, subject to the model’s minimum version |
| iPad | Experimental support for selected **Wi-Fi + Cellular** models running iPadOS 18 or later. Compare mobile data, APN and hotspot settings. Applying a profile requires one recognized line and a compatible recovery package |

## Updates and offline use

In **Settings**, turn off **Notify me about new versions** for silent checks, or turn off **Check for app updates** to check manually under **About → Check for updates**.

For regular iOS and iPadOS releases, leave both preview options off. A **release candidate (RC)** is a near-final build that Apple may still replace. A **beta** is an earlier test build. These options control which releases the app checks. CarrierPrism leaves OS installation to you.

If Windows loses internet access, the app switches to the local guide and cache. Online features return when connectivity comes back. **Offline mode** keeps network access off until you switch it back on and leaves USB available. Launching with `--offline` disables both network and USB for that session.

## Upgrading

Close CarrierPrism and back up its folder. Extract the new ZIP separately. Copy only **CarrierPrism.exe** and **README.txt** into your existing folder. Keep your original **Data** folder in place to preserve saved profiles, preferences and recovery files.

If the window fails to open, try the [startup helper for Windows](https://github.com/Joska123d/CarrierPrism/releases/download/v8.13.0/CarrierPrism-8.13.0-StartCheck-x64.zip).

## Help and credits

Open **Log** with **Ctrl + J**, choose **Copy summary** and describe what you did just before the issue in the [4PDA discussion](https://4pda.to/forum/index.php?showtopic=1131653). Keep the **Data** folder, full logs and personal screenshots private.

CarrierPrism is an independent Windows fork of [CarrierSelector](https://github.com/carrierselector/CarrierSelector) by **yvl86**. Thanks to the 4PDA community for field reports from Russia and Belarus.

[MIT license](ORIGINAL-LICENSE) · [Windows source](windows/app) · [Engine](windows/engine) · [Tests](windows/qa) · [Build guide in Russian](windows/BUILD.md) · [Release history in Russian](CHANGELOG.md)
