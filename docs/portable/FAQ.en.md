**[CarrierPrism](../../README.en.md) · [Русский](FAQ.md) · English**

# Frequently asked questions (FAQ)

Press **Ctrl + F1** in CarrierPrism 8.14.2. Search 34 offline answers in English and Russian. Try **Wi-Fi**, **SMS**, **roaming** or **APN**. Switch to **Feedback** to preview a support summary. Returning to **Questions** keeps the search and selected answer.

<a id="topfaq"></a>
[Getting started](#start) · [SIMs and profiles](#sims) · [Calls and texts](#call) · [Network and Apple services](#data) · [Changes and recovery](#safe) · [Downloads and updates](#files) · [Feedback](#help)

> <img src="caution.svg" alt="" width="18" height="18" align="absmiddle"> **You make changes to your iPhone or iPad at your own risk.** The author is not responsible for any consequences.

**Choose a question to see the answer.** Use **Ctrl + F** to find a question on this page.

<a id="start"></a>

## Getting started

<details>
<summary><b>Can I compare profiles without a phone?</b></summary>

Yes. Open Profile guide to compare examples. In Downloads, choose the model and OS version to save a package on your PC. Browsing and downloading leave the device unchanged.

</details>

<details>
<summary><b>Why is my iPhone or iPad missing over USB?</b></summary>

Connect one unlocked device with a data cable. Trust your own computer when prompted. Check whether Apple Devices or iTunes can see it, then open USB diagnostics. The Apple Mobile Device service is required.

</details>

<details>
<summary><b>What if the app will not start?</b></summary>

Extract the entire ZIP into a writable folder. Use Windows 10 x64 (22H2 or Enterprise LTSC 2021) or Windows 11 x64. The app includes .NET 10 and Python. If no window appears, open the separate StartCheck tool and select the extracted CarrierPrism.exe.

</details>

<details>
<summary><b>Which iPhone and iPad models can I use?</b></summary>

Use an iPhone 12 series or newer, or iPhone SE (3rd generation), with iOS 18 or later. An iPad must be a Wi-Fi + Cellular model with iPadOS 18 or later. Newer models can require a later OS. See About → Compatibility for the list.

</details>

<details>
<summary><b>What can I check on an iPad Cellular?</b></summary>

Test mobile data with the original profile first. If the services you need already work, there is no need to change the profile for 5G. The 5G icon alone is not conclusive. If diagnostics are available, check for an active NR connection while transferring data. Results depend on the model, iPadOS, carrier and location. Compare APN, tethering and 5G in the guide. iPhone voice features are not rated. Writing requires one recognized line and the original package for recovery. Writing and recovery have not been tested on a physical iPad.

</details>

[All sections](#topfaq)

<a id="sims"></a>

## SIMs and profiles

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
<summary><b>The 5G icon appeared. How can I tell whether I am using 5G?</b></summary>

Check your plan, model and coverage. During data transfer, look for an active NR connection and band in network diagnostics, if available. NSA also shows an LTE anchor. An icon or a speed test alone is inconclusive. A profile cannot add n78 or n79 hardware support or grant access to the carrier’s network.

</details>

<details>
<summary><b>What do Unknown and a dash in a comparison mean?</b></summary>

Unknown and a version number alone do not identify the active profile. A dash in a release comparison means that the value is missing on that side. It does not show that the feature is off. Read the device again and check the service before writing again.

</details>

[5G on iPad in Russia · references in Russian](5G-iPad.md) · [Device compatibility](Compatibility.md)

[All sections](#topfaq)

<a id="call"></a>

## Calls and texts

<details>
<summary><b>There is no VoLTE switch. Are 4G calls disabled?</b></summary>

The switch can be hidden. For example, on iPhone 17 Pro with iOS 27.3 (24C69), MTN_cy 74.0 enables VoLTE by default and hides the switch. Try a regular call with Wi-Fi off on the line you want to test. LTE staying active on that line is a good sign. With two SIMs, the data indicator may refer to the other line.

</details>

<details>
<summary><b>How can I test Wi-Fi Calling when LTE is strong?</b></summary>

Turn on Wi-Fi Calling for the line you want to test. When you can afford to miss a call, briefly turn on Airplane Mode, then turn Wi-Fi back on. Check Control Center for Wi-Fi next to that carrier. Try a regular incoming and outgoing call. Turn Airplane Mode off afterwards. Never test with an emergency number.

</details>

<details>
<summary><b>Wi-Fi Calling is on but calls fail. What should I check?</b></summary>

Try a different Wi-Fi network, confirm the selected line and restart the iPhone. If calls still fail, ask your carrier to check VoLTE, Wi-Fi Calling and the line’s registration with IMS, the system that handles calls. Confirm that your plan and region are eligible. Start with these checks before changing profiles or resetting network settings.

</details>

<details>
<summary><b>Wi-Fi calls work. Why am I missing SMS messages?</b></summary>

Carriers may support calls and texts over Wi-Fi differently. Ask someone to send a regular SMS instead of an iMessage or chat message. Compare delivery with and without cellular service. If only codes from one service are missing, check with the sender. Keep cellular service available for important sign-ins.

</details>

<details>
<summary><b>Will Wi-Fi Calling work abroad?</b></summary>

Compare the Wi-Fi Calling roaming setting in the guide for the exact version. In the iPhone 17 Pro example for iOS 27.3 (24C69), it is off in the included Telia_dk 68.0 and in Vodafone_ro 74.0, and on in Vodafone_tr 74.0. Even when allowed, availability and charges depend on the carrier, country and plan. Check before traveling.

</details>

<details>
<summary><b>Why does the voicemail button dial an unfamiliar number?</b></summary>

A profile can specify the mailbox number, including a foreign country code. Check the voicemail button field in the guide and verify the number and charges with your carrier. In Moscow, t2 lists 600 for use in the home region. MTS lists 0860 and 0861 for different mailbox services. If unsure, use your carrier’s app.

</details>

<details>
<summary><b>How can I get my MegaFon Visual Voicemail list back?</b></summary>

Dialing a mailbox and listing its recordings in the Phone app are separate features. Ask MegaFon whether Visual Voicemail is available on your line. Compare the IMAP settings in the guide with the original profile. Settings alone do not prove the service will work. If the list matters, check your recovery options first.

</details>

<details>
<summary><b>Does HD Voice on t2 prove that a call uses EVS?</b></summary>

No. HD Voice can also use AMR-WB. A profile may allow EVS, but the actual codec depends on the network, call path and both devices. A report about Magticom_ge, Vodafone_hu or MTS_ua only covers those call conditions. Compare calls to the same person from the same place. The HD label alone cannot identify the codec.

</details>

[Wi-Fi Calling requirements](https://support.apple.com/en-us/108066) · [Carrier settings](https://support.apple.com/en-us/109324)

[All sections](#topfaq)

<a id="data"></a>

## Network and Apple services

<details>
<summary><b>Should I accept a carrier settings update on my iPhone?</b></summary>

This is a normal carrier update. It can change available features. If you are comparing profiles and Not Now is offered, you can save a snapshot of both lines first. Mandatory updates install automatically. Read the device over USB again after the update, compare the profile and check the services you rely on.

</details>

<details>
<summary><b>What should I check in iMessage and FaceTime before switching profiles?</b></summary>

Confirm that your number is already active. In Settings, check Apps, Messages, Send &amp; Receive, and the number in FaceTime. Reactivation may require a paid international SMS and can take up to 24 hours. If verification is pending, avoid switching the service off and on repeatedly.

</details>

<details>
<summary><b>Personal Hotspot is missing or not working. Where do I start?</b></summary>

Check mobile data on the selected line with Wi-Fi off and confirm your plan allows tethering. Restart both devices. Look up the line in APN and MMS. Verify the cellular data and hotspot APNs separately with your carrier. Keep the previous values and enter only confirmed settings if the fields are editable.

</details>

<details>
<summary><b>Should I reset network settings if calls or Personal Hotspot stop working?</b></summary>

Check your plan, try another Wi-Fi network, verify APNs and restart first. A network reset clears saved Wi-Fi networks and passwords, and resets cellular, VPN and APN settings. Keep the details you need. If necessary, go to General, Transfer or Reset, Reset, then Reset Network Settings. Do not erase your device or delete eSIMs. A network reset does not prove a profile assignment was cleared.

</details>

[APN settings](https://support.apple.com/en-us/102483) · [Personal Hotspot](https://support.apple.com/en-us/111785)

[All sections](#topfaq)

<a id="safe"></a>

## Changes and recovery

<details>
<summary><b>What should I save before changing a profile?</b></summary>

Back up the device. In Recovery, check that you have the original package for the correct line. Use SIM history to save a snapshot for comparison. Close the app and copy its entire folder, including Data. A snapshot alone cannot restore a profile.

</details>

<details>
<summary><b>Why do 73.0 and 73.0.0 count as the same version?</b></summary>

A trailing zero component does not mean the profile changed. Files in the package may still differ. Open OS releases → Compare releases → My profiles to compare two packages for the same device model.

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
<summary><b>How can I check whether a reset removed the assignment?</b></summary>

Wait for the iPhone to register on the network. In Recovery, choose Check assignments, then Read via USB. Check each line separately. Matching names and versions alone are inconclusive. If the result is uncertain, keep Data and do not write again. On iPad you can compare assignments, but reset is unavailable.

</details>

<details>
<summary><b>Can I remove an old AirLift or CarrierSIM assignment?</b></summary>

Open Recovery → Check assignments. A CarrierSIM report is historical. Read the device to check the current profile. An IPCC reset does not confirm that an AirLift rule has been removed. Do not repeat the reset to test it.

</details>

[All sections](#topfaq)

<a id="files"></a>

## Downloads and updates

<details>
<summary><b>Why is a package available only as a ZIP?</b></summary>

Matching files against Apple and verifying the signature are separate checks. An archive in Data\Originals cannot be installed without a verified signature. Go online and open Settings → Verify ZIP. A new signature format may require an app update.

</details>

<details>
<summary><b>What works offline?</b></summary>

Saved data, this help and USB reads remain available. New downloads need a connection. After a network outage, the app reconnects automatically. If you enabled offline mode yourself, turn it off in Settings.

</details>

<details>
<summary><b>Why does Downloads still show RC and beta builds?</b></summary>

Downloads lists every available build for this model. A beta is an early test build. RC means release candidate. The switches control notifications and comparisons in OS releases. An RC and a final release with the same build can share a row. The app does not install an OS.

</details>

<details>
<summary><b>How do I update CarrierPrism and keep Data?</b></summary>

Close the app. Back up the entire old folder and extract the new ZIP separately. If your app already has a Data folder beside it, replace only CarrierPrism.exe and README.txt in the old folder. After a device write, do not overwrite Data with an older copy.

</details>

<details>
<summary><b>Does deleting a download affect the SIM?</b></summary>

No. In Downloads, open Downloaded, select the local copy and review the list before deleting. This removes a file on the PC. Changing the active profile requires a separate device operation.

</details>

[All sections](#topfaq)

<a id="help"></a>

## Feedback

<details>
<summary><b>How can I send feedback or report a problem on 4PDA?</b></summary>

Open Feedback or the log. Review the summary, copy it and paste it into the CarrierPrism topic. Describe the steps, what you expected and what happened. Nothing is sent automatically. Leave out Data, full logs, phone numbers and SIM or device identifiers.

</details>

**Ctrl + F1 → Feedback → Copy summary**. Add the shortest reproduction steps, expected result and actual result when posting to the [CarrierPrism topic on 4PDA](https://4pda.to/forum/index.php?showtopic=1131653). Review anything you add yourself. Copying sends nothing.

[![Preview of a support summary · CarrierPrism 8.14.2](screens8142/FeedbackEN.png)](screens8142/FeedbackEN.png)

## Finding an answer in a small window

In the search box, type a few letters and press **Enter** to open the first match. Press **↓** to move to the results.

[![Offline FAQ in a narrow window · CarrierPrism 8.14.2](screens8142/FaqSmallEN.png)](screens8142/FaqSmallEN.png)

[Back to the questions](#topfaq) · [Release notes](https://github.com/Joska123d/CarrierPrism/releases/tag/v8.14.2)
