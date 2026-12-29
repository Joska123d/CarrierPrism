<p align="center"><a href="README.md">Русский</a> · <strong>English</strong></p>

<h1 align="center">CarrierPrism 8.13.1</h1>
<p align="center"><strong>Compare carrier settings for your iPhone or cellular iPad</strong><br>
Portable for Windows 10 and 11 x64 · English and Russian</p>

<p align="center">
  <a href="https://github.com/Joska123d/CarrierPrism/releases/download/v8.13.1/CarrierPrism-8.13.1-Portable-Windows-x64.zip"><strong>Download from GitHub · Windows x64</strong></a>
  &nbsp; · &nbsp; <a href="https://github.com/Joska123d/CarrierPrism/releases/tag/v8.13.1">Release files</a>
  &nbsp; · &nbsp; <a href="#first-run">First run</a>
  &nbsp; · &nbsp; <a href="#upgrading">Upgrading</a>
</p>

Want Wi-Fi calling on one line and a working hotspot on both? Compare up to three carrier profiles side by side. Open a row to see where a setting comes from and how it varies by device, region or OS release. You can explore the built-in guide before connecting a phone.

**Switch to English** by opening **Настройки → Язык интерфейса → English**. The language changes immediately. You can switch back under **Settings → Interface language**.

[![CarrierPrism 8.13.1 settings in English, with the language selector and update controls](docs/portable/screens8131/LanguageEN.png)](docs/portable/screens8131/LanguageEN.png)

## What’s new in 8.13.1

**30 December 2026** · [Release history in Russian](CHANGELOG.md)

- **Cellular iPad.** The guide now explains which profile operations are available on iPad and what you need before applying a profile. [Check compatibility](#compatibility)
- **Resetting an assignment.** On a supported iPhone, a reset asks iOS to resume automatic profile selection for the chosen line. It keeps your eSIM and may leave an older assignment in place. [How to check the result](#checking-an-existing-assignment)
- **Glossary of terms.** Look for the labeled book button next to the connection status in the top bar. In a narrow window, press **Ctrl + D** or use **F1 → Glossary**.
- **Release candidates and betas.** The settings now explain [where to find preview builds](#updates-and-offline-use) and what the two switches control.
- **Offline ZIP checks.** The app can now recognize the 8.13.0 portable ZIP without an internet connection.

<details>
<summary><strong>Features introduced in 8.13.0</strong></summary>

- **English interface.** Change languages without restarting or leaving your current screen.
- **Check assignments.** Compare each SIM’s profile with the catalog and local history. You can also [read a CarrierSIM history file](#carriersim-history) without connecting a device.
- **Built-in glossary.** Press **Ctrl + D** or select the book icon to look up a term. When comparing profiles, expand a definition in place to keep your selections.
- **App updates.** CarrierPrism checks GitHub at startup and every six hours while open. A small notice appears when a new version of CarrierPrism is available. You choose when to download and install it.
- **Settings that fit your window.** Related controls sit side by side when there’s room and stack vertically in smaller windows. App updates and iOS or iPadOS release checks have separate controls.

</details>

## First run

1. Extract the entire ZIP into a writable folder on a local drive. Keep **CarrierPrism.exe**, **README.txt** and **Data** together. Run **CarrierPrism.exe**. The app includes .NET and Python.
2. Open **Profile guide → All models**. Choose your device and OS build to explore the offline archive. To find the build number on your device, open **Settings → General → About** and tap the software version.
3. Use **Downloads** to save one profile, a selection or the whole catalog to your PC. Downloading profiles leaves the device unchanged.
4. To check your own SIM or eSIM, connect one unlocked device by USB and trust your PC. Windows needs the Apple driver and device service supplied with Apple Devices or iTunes. Open **Wizard**, choose a line and review the differences.

> **Before changing a profile**, back up your device and the app folder. Record your APN settings for mobile data, MMS and Personal Hotspot. Check the files for your line in **Recovery**. After a restart, unlock the device and check both lines before trying another change.

Carrier settings can change which options appear. Whether calls, SMS, 5G or tethering actually work depends on your carrier, plan, hardware and location.

## Checking an existing assignment

[Recovery after using CarrierSIM or another app](docs/portable/Recovery.md#english)

Open **Recovery → Check assignments** to see the last profile name and version read for each SIM. Connect and unlock your device, then refresh over USB for a current reading. Compare it with the catalog and any local record in **Data**. On iPad you can compare profiles, but you cannot reset an assignment.

On a supported iPhone, selecting a single line only changes the checkboxes. To reset it, choose **Reset…** under **Reset assignment** and review the confirmation. Afterward, open **Check assignments → Read via USB** again and check both lines. If the same profile is still active, check the operation result. The profile name and version alone cannot identify the original tool or prove that a previous CarrierSIM or AirLift assignment was removed. Restoring a saved package is a separate operation. It does not automatically clear an assignment.

[Example in Russian](docs/portable/screens8131/Assignments.png) · [More about the results in Russian](docs/portable/Windows.md#assignments)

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
| iPad | Supported **Wi-Fi + Cellular** models with iPadOS 18 or later. Wi-Fi-only models are excluded |

On iPad, use the iPadOS catalog to compare mobile data, APN, hotspot and supported 5G settings. You can also check an assignment. Applying a profile requires one recognized SIM or eSIM and the exact original package for recovery. Resetting an assignment, updating an assigned profile and rolling back that update are unavailable on iPad. A carrier profile cannot add independent calls using the iPad’s SIM.

The iPad tests used simulated devices. Writing and restoring a profile on a physical iPad have not been verified.

## Updates and offline use

In **Settings**, turn off **Notify me about new versions** for silent checks, or turn off **Check for app updates** to check manually under **About → Check for updates**.

In **Settings**, **Include release candidates** and **Include beta releases** control notifications and catalog comparisons in **OS releases**. A **release candidate (RC)** is a near-final build that Apple may still replace. A **beta** is an earlier test build.

**Downloads** lists every build found for the selected model, including RC and beta builds, even when both switches are off. If Apple releases the same build as both an RC and a final version, you may see a single entry. Check the build number in parentheses. CarrierPrism leaves OS installation to you.

If Windows loses internet access, the app switches to the local guide and cache. Online features return when connectivity comes back. **Offline mode** keeps network access off until you switch it back on and leaves USB available. Launching with `--offline` disables both network and USB for that session.

## Upgrading

Close CarrierPrism and back up its folder. Extract the new ZIP separately. Copy only **CarrierPrism.exe** and **README.txt** into your existing folder. Keep your original **Data** folder in place to preserve saved profiles, preferences and recovery files.

If the window fails to open, use the separate startup helper. [Download from GitHub · StartCheck for Windows](https://github.com/Joska123d/CarrierPrism/releases/download/v8.13.1/CarrierPrism-8.13.1-StartCheck-x64.zip).

## Help and credits

Open **Log** with **Ctrl + J**, choose **Copy summary** and describe what you did just before the issue in the [4PDA discussion](https://4pda.to/forum/index.php?showtopic=1131653). Keep the **Data** folder, full logs and personal screenshots private.

CarrierPrism is an independent Windows fork of [CarrierSelector](https://github.com/carrierselector/CarrierSelector) by **yvl86**. Thanks to the 4PDA community for field reports from Russia and Belarus.

[MIT license](ORIGINAL-LICENSE) · [Windows source](windows/app) · [Engine](windows/engine) · [Tests](windows/qa) · [Build guide in Russian](windows/BUILD.md) · [Release history in Russian](CHANGELOG.md)
