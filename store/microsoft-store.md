# Coworker for Windows: Microsoft Store (Partner Center)

Everything that goes into Partner Center for the Windows app, kept here so a submission starts from it. The texts in
the fenced blocks are what the listing says, word for word. They start from the iPhone listing
(`../../coworker/ios/store/app-store.md`), changed to what the Windows app does.

## Where it stands (13 Nov 2026)

| Step | State |
|---|---|
| Partner Center account | Sign in as `minas@humanlike.co`: company account of **HUMANLIKE SINGLE MEMBER P.C.**, Active, vetting Authorized, seller ID 95960610. (`minas@theunivation.onmicrosoft.com` has no Store program; `mmkontis@theunivation.com` has an empty Apps and games.) |
| Name reservation | Done 13 Nov as an **MSIX or PWA app**: `Coworker: Voice Dictation`, Store ID `9P5GNL1R68QB`, https://apps.microsoft.com/detail/9P5GNL1R68QB. The same account also holds an empty "EXE or MSI app" named `Coworker - Voice Dictation app by Humanlike` (made by hand, not used: an EXE in the Store needs a code-signing certificate, which we are not buying) |
| Package identity | `Name` `HUMANLIKESINGLEMEMBERP.C.CoworkerVoiceDictation`, `Publisher` `CN=F6E9DFD4-8AF8-48B5-8694-EDC59D5F3987`, `PublisherDisplayName` `HUMANLIKE SINGLE MEMBER P.C.`; package family name `HUMANLIKESINGLEMEMBERP.C.CoworkerVoiceDictation_snfhpgsgejttc` |
| Store package | Not built yet: needs the Windows PC, see "Building the Store edition (on the Windows PC)" below |
| Listing texts | Drafted below, English (United States) and Greek |
| Screenshots | Not made. Plan below; taken from the 1.4.1 build once its pages are in |
| Age rating, privacy, properties | Answers drafted below, nothing entered |
| Pricing | Free. Coworker Pro is bought on humanlike.co (Microsoft lets a non-game app use its own purchase system) |
| Reviewer sign-in | Not made. The Store's testers need an account: add `microsoft-review@humanlike.co` to `coworker_review_logins` as for Apple and Google Play, and give its email and code in "Notes for certification" |

## The Store edition (what differs from the website edition)

| | Website edition | Store edition |
|---|---|---|
| Package | `Coworker-<version>-win-x64.exe` (Inno Setup, per user) | MSIX (`.msixupload`), x64 and ARM64 in one bundle |
| Signing | Ed25519 update signature; no Authenticode certificate yet | Signed by the Store |
| Updates | The app updates itself (appcast-windows.xml) | The Store updates it; the in-app updater and "Check for Updates" are off |
| Start at sign-in | `HKCU\...\Run` value | A `windows.startupTask` in the manifest (the Settings switch calls the StartupTask API) |
| Sign-in link | `coworker-auth://` written to the registry | `windows.protocol` in the manifest |
| Capabilities | none to declare | `runFullTrust` (restricted, needs the justification below), `microphone`, `internetClient` |
| Data folder | `%LOCALAPPDATA%\Coworker` | The package's own local folder |

Everything else is the same app and the same code.

## Building the Store edition (on the Windows PC)

Only Windows can build it. Work on branch `claude/coworker-windows-msix-store` and hand back:

1. `Coworker_1.0.1.0_x64_arm64.msixupload` (x64 alone if ARM64 fails), package version `1.0.1.0`: the Store wants
   the fourth number to be 0, and every later Store upload needs a higher version.
2. The six screenshots under "Screenshots" below, PNG 1920 x 1200, drawn by `Helpers/DevCapture.cs` from a
   signed-in test account with sample data.
3. Both as assets of a GitHub prerelease `store-v1.0.1` on the public mirror `mmkontis/coworker-windows`, with the
   App Certification Kit report. The Mac uploads them to Partner Center. Nothing is submitted from the PC.
4. The code pushed to the branch, and the Windows cells in `PARITY.md` updated.

One build of the code serves both editions: the app checks at run time whether it runs from a package
(`GetCurrentPackageFullName` returns `APPMODEL_ERROR_NO_PACKAGE` when it does not). When packaged:

- **Updates:** `UpdateService` never starts or checks, and "Check for Updates" is hidden in Settings and the tray.
- **Start at sign-in:** `StartupService` uses `Windows.ApplicationModel.StartupTask.GetAsync("CoworkerStartup")`
  (`RequestEnableAsync`, `Disable`, and its `State`, which the user can also change in Task Manager), not the
  `Run` value.
- **Sign-in link:** no `HKCU\Software\Classes` writes; the manifest declares `coworker-auth` and `coworker`. Read
  the link from `AppInstance.GetCurrent().GetActivatedEventArgs()` (kind `Protocol`) as well as from the command
  line, and keep forwarding it to the running copy through the existing pipe.
- **Microphone:** the consent check reads `...\ConsentStore\microphone\<package family name>`, not `NonPackaged`.
- **Data folder:** unchanged (`%LOCALAPPDATA%\Coworker`; MSIX redirects it into the package's folder).

In both editions, port **Delete account** from the Mac (Settings, account section, asks first, then the same
server call the Mac and Android use): Windows has none, and "Notes for certification" below points the Store's
testers to it. Check every step of those notes against the Store build and correct the notes where the Windows app
differs (the setup steps, for one).

The package:

- `Package.appxmanifest`: the identity above, `DisplayName` `Coworker: Voice Dictation`, `TargetDeviceFamily`
  `Windows.Desktop` from `10.0.17763.0` (`MaxVersionTested` `10.0.26100.0`), `Executable="Coworker.exe"` with
  `EntryPoint="Windows.FullTrustApplication"`, capabilities `rescap:runFullTrust`, `internetClient` and the device
  capability `microphone`, extensions `uap:Protocol` (`coworker-auth`, `coworker`) and `uap5:StartupTask`
  (`TaskId` `CoworkerStartup`, `Enabled="false"`, `DisplayName` `Coworker`).
- Tiles and logos made from `Assets/coworker-icon.png`: `Square44x44Logo` (with the unplated `targetsize`
  16, 24, 32, 48 and 256), `Square150x150Logo`, `Wide310x150Logo`, `StoreLogo` (50 x 50) and `SplashScreen`.
- Build the Store package with `msbuild Coworker.csproj /restore /p:Configuration=Release /p:Platform=x64
  /p:WindowsPackageType=MSIX /p:GenerateAppxPackageOnBuild=true /p:UapAppxPackageBuildMode=StoreUpload
  /p:AppxBundle=Always /p:AppxBundlePlatforms="x64|arm64" /p:AppxPackageSigningEnabled=false`. The website build
  keeps `WindowsPackageType=None`, so the installer does not change.

Checks before handing it over:

- The Windows App Certification Kit passes on the package (`appcert.exe test -appxpackagepath ...`).
- A locally installed copy (signed with a throwaway test certificate, or the layout registered in Developer Mode)
  signs in through the browser link, types a take into Notepad with Ctrl+Shift, turns start at sign-in on and off,
  makes no update check, and keeps its session after quit and relaunch.
- `installer/create_installer.ps1` still builds the website installer and it behaves as before.

## Listing (English, United States)

Product name

```
Coworker: Voice Dictation
```

Short description (shown under the name; 200)

```
Hold two keys and talk. Coworker types what you say into the app you are in: clean, punctuated, without the ums.
```

Description (10,000)

```
Coworker turns your voice into clean, ready-to-send text on your PC. Hold Ctrl+Shift, speak naturally, let go, and your words appear where your cursor is: in Outlook, Word, Slack, Teams, WhatsApp, your browser, your code editor or anywhere else you can type.

WHAT YOU GET
• Dictation in every app: hold the keys and talk. No window to switch to, nothing to paste.
• Clean text: filler words taken out, punctuation and capitals put in, and the words fitted to the sentence and the field you are in (digits in a postal code or a card number, no full stop in a name).
• Speak for as long as you hold the keys.
• Several languages: dictate in English, Greek and many more, or let Coworker tell which one you spoke.
• Translate as you talk: hold the Translate keys and what you say is typed in another language.
• Your Dictionary: teach Coworker names and terms so they are spelled right every time.
• Shortcuts: say a phrase and Coworker types a text you saved, opens an app or runs your steps.
• History: every dictation kept, searchable, copied or pasted again in one click.
• Analytics: how many words you dictated and how much time you saved.
• A small floating bar that shows when Coworker is listening, and a tray menu to change the model and the language.
• One account on Windows, Mac, iPhone and Android.

FREE AND PRO
Coworker is free to start. Coworker Pro gives you unlimited dictation on all your devices, with monthly and yearly plans bought on humanlike.co.

PRIVACY
Coworker listens only while you hold the keys. What you say is sent to Humanlike's servers to be turned into text, and your dictations stay in your account so you can find them again.

HOW IT TYPES INTO OTHER APPS
Coworker watches for its own shortcut, and when your words come back it puts them into the text box you were in, the way a paste does. It does not read what you type and it never types into a password field.

Terms of Use: https://humanlike.co/terms
Privacy Policy: https://humanlike.co/privacy
```

What's new in this version

```
The first version of Coworker in the Microsoft Store.
```

Product features (up to 20, 200 each)

```
Hold Ctrl+Shift and talk: your words are typed into the app you are in
Clean text: punctuation and capitals put in, filler words taken out
Text fitted to the field: digits in a postal code or card number, no full stop in a name
Speak for as long as you hold the keys
Dictate in English, Greek and many more languages
Hold the Translate keys to have what you say typed in another language
Your own Dictionary of names and terms
Voice shortcuts that type a saved text, open an app or run your steps
History of every dictation, with search, copy and paste
Analytics: words dictated and time saved
One account on Windows, Mac, iPhone and Android
```

Search terms (7, 30 characters each, 21 words in all)

```
dictation
voice typing
speech to text
transcription
voice to text
speech recognition
dictate
```

Copyright and trademark info

```
2026 Univation
```

| Field | Value |
|---|---|
| Category | Productivity |
| Website | https://humanlike.co/coworker |
| Support contact | https://humanlike.co/support |
| Privacy policy URL | https://humanlike.co/privacy |
| Additional license terms | https://humanlike.co/terms |
| Developed by | Humanlike |
| Markets | All markets the account can sell in |
| Price | Free |
| Hardware | Minimum: a microphone, 4 GB of memory. Windows 10 version 1809 or later, x64 or ARM64 |
| Languages the listing is in | English (United States), Greek. The app's own screens are English |

## Listing (Greek)

Product name: the same.

Short description

```
Κράτα πατημένα δύο πλήκτρα και μίλα. Το Coworker γράφει ό,τι λες στην εφαρμογή που βρίσκεσαι: καθαρά, με στίξη, χωρίς τα «εεε».
```

Description

```
Το Coworker κάνει τη φωνή σου καθαρό κείμενο, έτοιμο για αποστολή, στον υπολογιστή σου. Κράτα πατημένα τα Ctrl+Shift, μίλα φυσικά, άφησέ τα, και τα λόγια σου εμφανίζονται εκεί που είναι ο κέρσορας: στο Outlook, στο Word, στο Slack, στο Teams, στο WhatsApp, στον browser, στον editor σου ή οπουδήποτε αλλού γράφεις.

ΤΙ ΠΑΙΡΝΕΙΣ
• Υπαγόρευση σε κάθε εφαρμογή: κράτα τα πλήκτρα και μίλα. Χωρίς αλλαγή παραθύρου, χωρίς επικόλληση.
• Καθαρό κείμενο: χωρίς λέξεις-γεμίσματα, με σημεία στίξης και κεφαλαία, ταιριασμένο στην πρόταση και στο πεδίο που γράφεις (ψηφία σε ταχυδρομικό κώδικα ή αριθμό κάρτας, χωρίς τελεία σε όνομα).
• Μίλα όσο κρατάς τα πλήκτρα.
• Πολλές γλώσσες: υπαγόρευσε στα Ελληνικά, στα Αγγλικά και σε πολλές ακόμη, ή άφησε το Coworker να καταλάβει ποια μίλησες.
• Μετάφραση την ώρα που μιλάς: κράτα τα πλήκτρα της μετάφρασης και ό,τι λες γράφεται σε άλλη γλώσσα.
• Το Λεξικό σου: μάθε στο Coworker ονόματα και όρους, για να γράφονται σωστά κάθε φορά.
• Συντομεύσεις: πες μια φράση και το Coworker γράφει ένα κείμενο που αποθήκευσες, ανοίγει μια εφαρμογή ή τρέχει τα βήματά σου.
• Ιστορικό: κάθε υπαγόρευση μένει, βρίσκεται με αναζήτηση και αντιγράφεται ή επικολλάται ξανά με ένα κλικ.
• Στατιστικά: πόσες λέξεις υπαγόρευσες και πόσο χρόνο κέρδισες.
• Μια μικρή αιωρούμενη μπάρα που δείχνει πότε σε ακούει το Coworker, και ένα μενού στη γραμμή εργασιών για το μοντέλο και τη γλώσσα.
• Ένας λογαριασμός σε Windows, Mac, iPhone και Android.

ΔΩΡΕΑΝ ΚΑΙ PRO
Το Coworker ξεκινά δωρεάν. Το Coworker Pro σού δίνει απεριόριστη υπαγόρευση σε όλες τις συσκευές σου, με μηνιαίο και ετήσιο πρόγραμμα που αγοράζεις στο humanlike.co.

ΑΠΟΡΡΗΤΟ
Το Coworker ακούει μόνο όσο κρατάς τα πλήκτρα. Ό,τι λες στέλνεται στους διακομιστές της Humanlike για να γίνει κείμενο, και οι υπαγορεύσεις σου μένουν στον λογαριασμό σου για να τις ξαναβρίσκεις.

ΠΩΣ ΓΡΑΦΕΙ ΣΕ ΑΛΛΕΣ ΕΦΑΡΜΟΓΕΣ
Το Coworker περιμένει μόνο τη δική του συντόμευση, και όταν τα λόγια σου γυρίσουν τα βάζει στο πεδίο κειμένου που βρισκόσουν, όπως μια επικόλληση. Δεν διαβάζει ό,τι πληκτρολογείς και δεν γράφει ποτέ σε πεδίο κωδικού.

Όροι χρήσης: https://humanlike.co/terms
Πολιτική απορρήτου: https://humanlike.co/privacy
```

Search terms

```
υπαγόρευση
φωνητική πληκτρολόγηση
ομιλία σε κείμενο
απομαγνητοφώνηση
φωνή σε κείμενο
αναγνώριση ομιλίας
dictation
```

## Age rating (IARC questionnaire)

Category: Utility, Productivity, Communication or Other. Every content question "No" (no violence, fear, sexuality,
gambling, drugs, crude language). Does the app let users interact or exchange content with other users: No (the
chat is with Coworker's assistant only). Does it share the user's location: No. Does it let users buy digital
goods: No inside the app (plans are bought on the website). Unrestricted internet access: No (it opens its own
sign-in, help and plan pages only). Expected result: 3+ everywhere, as on the App Store (4+).

## Privacy ("Does this product access, collect or transmit personal information?": Yes)

The same answers as App Privacy on the App Store and the data safety form on Google Play; nothing is used for
advertising or tracking, everything is linked to the account.

| Data | Used for |
|---|---|
| Email address, name | The account |
| User and device ids | App functionality |
| Audio | Dictation; recordings are kept with the account |
| Transcripts, the Dictionary, shortcuts, meeting notes | App functionality |
| Which app and text field a dictation went into (name, label, type; never what is typed there) | Fitting the text to the field, the per-app statistics |
| Words dictated, time saved | App functionality, analytics |
| Diagnostics | App functionality |

## Restricted capability: why Coworker needs runFullTrust

```
Coworker is a dictation tool for the whole desktop. The user holds a keyboard shortcut in any app, speaks, and Coworker types the words into the text box they were in. That needs three things a sandboxed app cannot do: (1) notice its own shortcut while another app is in front (a low-level keyboard hook that looks only for the chosen modifier keys and never records what is typed); (2) put the finished text into the other app (the clipboard and a paste, checked through UI Automation so it never goes into a password field); (3) a tray icon and a small always-on-top bar that shows when it is listening. It is a WinUI 3 desktop app built with the Windows App SDK. It installs no drivers and no services, and it does not run as administrator.
```

## Notes for certification

```
Sign in: choose "Continue with email", enter the email below, then the 6-digit code below. No email is sent to that address.
Email: <the reviewer's address>   Code: <the reviewer's code>

What Coworker does: you speak and it types. After signing in and the three setup steps (Microphone, Paste into apps, Try it), open Notepad, click in it, hold Ctrl+Shift, say a sentence and let go: the sentence is typed into Notepad. The same works in any app. Esc cancels a dictation.

The microphone is open only while the keys are held. What is said is sent to our server (api.humanlike.co) to be turned into text.

The tray icon (near the clock) opens a small panel to change the transcription model and the languages. Closing the main window keeps Coworker running in the tray; "Quit Coworker" in the tray menu ends it.

Plans: Coworker is free to start. Coworker Pro is bought on our website (Settings > Account > Billing opens it in the browser); nothing is sold inside the app.

Deleting the account: Settings > Account > Delete account.
```

## Screenshots (to make from the Store build of 1.0.1)

At least one, up to ten; PNG, 1366 x 768 or larger (taken at 1920 x 1200). In this order, each with a caption of at
most 200 characters:

1. The floating bar over an email being dictated. "Hold Ctrl+Shift and talk. Your words are typed where your cursor is."
2. Dashboard. "See how much you dictated and how much time it saved."
3. History. "Every dictation kept. Search it, copy it, paste it again."
4. Dictionary. "Teach Coworker the names and terms you use."
5. Voice commands. "Say a phrase to type a saved text, open an app or run your steps."
6. Settings, language and Translate shortcut. "Dictate in many languages, or have what you say typed in another one."

The app can draw its own pages to PNG from a Debug build (`Helpers/DevCapture.cs`), so the pages come from a signed-in
test account with sample data, never from a real one. Store logos come from `Assets/` (the 300 x 300 tile and the
square icon).

## Not done, needs Minas

- Sign in to Partner Center (https://partner.microsoft.com/dashboard) so the name can be reserved and the draft
  entered. If there is no developer account yet, it has to be opened by the company (a one-time fee, identity
  checks): that cannot be done for him.
- The reviewer's login (`microsoft-review@humanlike.co` in `coworker_review_logins`).
- A code-signing certificate for the website installer is a separate matter (Azure Trusted Signing or an OV
  certificate, `installer/README.md`): the Store edition does not need one.
