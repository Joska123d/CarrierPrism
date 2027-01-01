# CarrierPrism Cross 8.14.1

[Русский](README.md) · **English**　|　[Download Cross](https://github.com/Joska123d/CarrierPrism/releases/tag/cross-v8.14.1) · [Windows app with USB support](https://github.com/Joska123d/CarrierPrism/releases/tag/v8.14.1)

**What changed in a carrier profile after an iOS or iPadOS update?** Choose your device and build, find a profile, then open Versions. Cross shows which settings changed and where each value came from. It works offline without a connected device.

![iPhone 17 Pro profiles on iOS 27.2.1 with separate Firmware and Bundled lists](images/profiles-en.png)

## Choose your edition

[Linux x64](https://github.com/Joska123d/CarrierPrism/releases/download/cross-v8.14.1/CarrierPrism-Cross-8.14.1-linux-x64.tar.gz)　·　[Linux ARM64](https://github.com/Joska123d/CarrierPrism/releases/download/cross-v8.14.1/CarrierPrism-Cross-8.14.1-linux-arm64.tar.gz)　·　[Windows x64](https://github.com/Joska123d/CarrierPrism/releases/download/cross-v8.14.1/CarrierPrism-Cross-8.14.1-win-x64.zip)　·　[Browser guide](https://github.com/Joska123d/CarrierPrism/releases/download/cross-v8.14.1/CarrierPrism-Cross-8.14.1-Guide.zip)

**On macOS or Windows ARM64**, you can try the [standalone HTML file](BROWSER.md). Extract the ZIP and open the file in a browser. It includes all 751 catalogs, comparison and the glossary. CPRX import and report viewing require Cross desktop. See the [test matrix](CHECKS.md).

## Getting started

| Task | Where to go |
| --- | --- |
| See the contents of a build | Devices & OS → model name or Axxxx number → release → Profiles |
| Find one profile | Type `=MTN_cy` for an exact match or `@CY` to search by country |
| Compare two profiles | Select the first one, click Compare with…, then select the second one. Choose Differences only to hide matches |
| Compare a profile across builds | Open Versions on the profile card and choose another build for that model |
| Look up IMS, SWB or USSD | The Glossary has 44 terms. Press F1 for 12 searchable answers |
| Read a local report | In Recovery choose a `plan.json`, `result.json` or `journal.json` file up to 128 KiB |

**Cross is a read-only guide.** It does not connect to a phone over USB, install profiles or remove assignments. A report in Recovery describes what happened when it was written. For device operations use [CarrierPrism for Windows x64](https://github.com/Joska123d/CarrierPrism/releases/tag/v8.14.1).

## Reading a comparison

Cross lists 65 device variants and 7,571 release records. The 751 saved catalogs contain 372,920 rows tied to specific models, boards and builds. Choose “With profiles only” to hide builds with no saved catalog. The 19 guided examples overlap with the archive.

- In the iPhone 17 Pro example for **iOS 27.2.1 (24B156)**, Firmware lists 679 profiles and Bundled lists two more.
- For **iOS 27.4 beta 1 (24D5036h)** on that device, the firmware contains 680 profiles. An exact search for `=MTN_cy` returns one version, **74.5.1**.
- A comparison across the two builds of this beta shows **0 / 31**. All 31 recorded fields for this profile match. Other profiles and other parts of the OS may still differ.

![MTN_cy across two iOS 27.4 beta 1 builds with distinct build IDs](images/compare-en.png)

The line under each value identifies its source. If a setting is absent, Cross explains which field or section is missing. An omitted setting does not imply a disabled service. Wi-Fi Calling, VoLTE, EVS and 5G also depend on the device, network, SIM and plan. On an iPad, start with the mobile data settings.

On iPhone 17 Pro with iOS 27.2.1 (24B156), **Tele2_ru 73.0** and **MobiCom_mn 73.0** differ in 14 of 31 fields. That includes the MMS center. Both profiles have this setting, but its values differ.

## Reference data without a phone

In Profiles, open **Reference…**. Choose a `.cprx` file exported from the Windows app or select **Check GitHub**. Cross makes no request at startup. When the built-in set is current, the app skips the download.

1. Before you confirm, review the date, size, source, models, builds and profile list. CPRX/1 accepts up to 24 MiB and 20,000 rows.
2. Cross compares GitHub downloads against the size and SHA-256 digest in the release. It checks known catalogs against reference rows and labels compatible rows from new builds separately. A checksum alone cannot prove authorship or establish an Apple signature.
3. Apply set changes only the examples. The archive of 751 catalogs stays in place. In Reference, you can review and restore the previous set or return to built-in examples.

![Previewing a CPRX file before applying a reference update](images/review-en.png)

<details>
<summary><strong>Frequently asked questions and shortcuts</strong></summary>

![Searchable questions and answers](images/faq-en.png)

**F1** opens help. **Ctrl+F** focuses search on pages that support it. Use the controls at the top right to switch language and theme.

On Windows and Linux the example set is stored beside the app in `ReferenceData/Reference.cprs`. Keep the libraries in the app folder. Keep the Data folder used by the main Windows app separate.

</details>

## Running and testing

[Linux](packaging/README-Linux.md) · [Windows](packaging/README-Windows.md) · [macOS status](packaging/README-macOS.md) · [Build and verification](BUILD.md)

Desktop packages include .NET 10. No Python installation is required. Select the correct OS and processor from the [list of tested packages](https://github.com/Joska123d/CarrierPrism/releases/tag/cross-v8.14.1).

**yvl86** created the original [CarrierSelector](https://github.com/carrierselector/CarrierSelector). [Joska123d](https://github.com/Joska123d) maintains the CarrierPrism Cross release.

[MIT](ORIGINAL-LICENSE) · [Third-party notices](Notices/README.md)
