**[CarrierPrism](../../README.en.md) · [Русский](FAQ.md) · English**

# Frequently asked questions (FAQ)

Press **Ctrl + F1** in CarrierPrism 8.14.1 or go to **About → Frequently asked questions (FAQ)**. All 20 answers are available offline in the app. Try a word such as **USB**, **AirLift** or **beta** in either language.

[Getting started](#start) · [Profiles and service](#sims) · [Changes and recovery](#safe) · [Downloads and updates](#files) · [Getting help](#help)

> <img src="caution.svg" alt="" width="18" height="18" align="absmiddle"> **You make changes to your iPhone or iPad at your own risk.** The author is not responsible for any consequences.

<a id="topfaq"></a>
**Choose a question to see the answer.** Use **Ctrl + F** to find a question on this page.

<a id="start"></a>

## Getting started

<details>
<summary><b>Can I compare profiles without a phone?</b></summary>

Yes. Open Profile guide to compare examples. In Downloads, choose the model and OS version to save a package on your PC. Browsing and downloading leave the device unchanged.

</details>

<details>
<summary><b>What if the app will not start?</b></summary>

Extract the entire ZIP into a writable folder. Use Windows 10 x64 (22H2 or Enterprise LTSC 2021) or Windows 11 x64. The app includes .NET 10 and Python. If no window appears, open the separate StartCheck tool and select the extracted CarrierPrism.exe.

</details>

<details>
<summary><b>Why is my iPhone or iPad missing over USB?</b></summary>

Connect one unlocked device with a data cable. Trust your own computer when prompted. Check whether Apple Devices or iTunes can see it, then open USB diagnostics. The Apple Mobile Device service is required.

</details>

<details>
<summary><b>Which iPhone and iPad models can I use?</b></summary>

Use an iPhone 12 series or newer, or iPhone SE (3rd generation), with iOS 18 or later. An iPad must be a Wi-Fi + Cellular model with iPadOS 18 or later. Newer models can require a later OS. See About → Compatibility for the list.

</details>

<details>
<summary><b>What can I check on an iPad Cellular?</b></summary>

Compare mobile data, APN, Personal Hotspot and 5G settings. iPhone voice features are outside this comparison. Writing requires one recognized line and an original package for recovery. Writing and restoring on a physical iPad have not been tested.

</details>

<a id="sims"></a>

## Profiles and service

<details>
<summary><b>How do I tell two SIMs from the same carrier apart?</b></summary>

Select the line in Wizard. Check both rows of the plan before confirming. To change only one SIM, leave the other unchanged. When comparing snapshots, match the lines manually if the app cannot tell them apart.

</details>

<details>
<summary><b>Does a profile guarantee Wi-Fi Calling, VoLTE or 5G?</b></summary>

No. The profile describes settings. Availability also depends on the device, network and services enabled for the line. For Wi-Fi Calling, check the label on that line in Control Center. The Wi-Fi icon alone only shows a network connection.

</details>

<details>
<summary><b>Can I switch only the Wi-Fi Calling preference?</b></summary>

CarrierPrism selects an entire profile. You cannot edit just the Wi-Fi preference. Even if a profile prefers Wi-Fi, the device and network also affect how a call connects. Compare the other settings before switching profiles.

</details>

<details>
<summary><b>What do Unknown and a dash in a comparison mean?</b></summary>

Unknown and a version number alone do not identify the active profile. A dash in a release comparison means that the value is missing on that side. It does not show that the feature is off. Read the device again and check the service before writing again.

</details>

<details>
<summary><b>Why do 73.0 and 73.0.0 count as the same version?</b></summary>

A trailing zero component does not mean the profile changed. Files in the package may still differ. Open OS releases → Compare releases → My profiles to compare two packages for the same device model.

</details>

<a id="safe"></a>

## Changes and recovery

<details>
<summary><b>What should I save before changing a profile?</b></summary>

Back up the device. In Recovery, check that you have the original package for the correct line. Use SIM history to save a snapshot for comparison. Close the app and copy its entire folder, including Data. A snapshot alone cannot restore a profile.

</details>

<details>
<summary><b>USB disconnected. Should I write again?</b></summary>

Unlock the device and read it again first. Compare each SIM with the plan and the previous snapshot. If the result is still uncertain, avoid repeating the write. Copy a summary from Log for troubleshooting.

</details>

<details>
<summary><b>How is rollback different from restoring the original profile?</b></summary>

On iPhone, a rollback returns to the saved version in use just before the update. You might already have changed that profile. To restore the original package, check the recovery data for that SIM in Recovery.

</details>

<details>
<summary><b>Can I remove an old AirLift or CarrierSIM assignment?</b></summary>

Open Recovery → Check assignments. A CarrierSIM report is historical. Read the device to check the current profile. An IPCC reset does not confirm that an AirLift rule has been removed. Do not repeat the reset to test it.

</details>

[Recovery options and limits](Recovery.md#english)

<a id="files"></a>

## Downloads and updates

<details>
<summary><b>What works offline?</b></summary>

Saved data, this help and USB reads remain available. New downloads need a connection. After a network outage, the app reconnects automatically. If you enabled offline mode yourself, turn it off in Settings.

Starting CarrierPrism with `--offline` disables both internet access and USB for that session. To read a device without going online, start the app normally and turn on **Offline mode** in Settings.

</details>

<details>
<summary><b>Why does Downloads still show RC and beta builds?</b></summary>

Downloads lists every available build for this model. A beta is an early test build. RC means release candidate. The switches control notifications and comparisons in OS releases. An RC and a final release with the same build can share a row. The app does not install an OS.

</details>

<details>
<summary><b>Why is a package available only as a ZIP?</b></summary>

Matching files against Apple and verifying the signature are separate checks. An archive in `Data\Originals` cannot be installed without a verified signature. Go online and open Settings → Verify ZIP. A new signature format may require an app update.

</details>

<details>
<summary><b>Does deleting a download affect the SIM?</b></summary>

No. In Downloads, open Downloaded, select the local copy and review the list before deleting. This removes a file on the PC. Changing the active profile requires a separate device operation.

</details>

<details>
<summary><b>How do I update CarrierPrism and keep Data?</b></summary>

Close the app. Back up the entire old folder and extract the new ZIP separately. If your app already has a Data folder beside it, replace only CarrierPrism.exe and README.txt in the old folder. After a device write, do not overwrite Data with an older copy.

</details>

<a id="help"></a>

## Getting help

<details>
<summary><b>What can I share on 4PDA if something goes wrong?</b></summary>

In Log, choose Copy summary. Review the text and add the steps and expected result. The app does not send anything in the summary automatically. Keep Data, full logs, phone numbers and SIM or device identifiers private.

</details>

[CarrierPrism discussion on 4PDA](https://4pda.to/forum/index.php?showtopic=1131653&view=findpost&p=146515540)

## Finding an answer in a small window

In the search box, type a few letters and press **Enter** to open the first match. Press **↓** to move to the results.

[![Offline FAQ in a narrow window · CarrierPrism 8.14.1](screens8141/FaqSmallEN.png)](screens8141/FaqSmallEN.png)

[Back to the questions](#topfaq) · [Release notes](https://github.com/Joska123d/CarrierPrism/releases/tag/v8.14.1)
