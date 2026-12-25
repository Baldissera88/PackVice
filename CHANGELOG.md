# Changelog

All versions of PackVice, newest first.

### At a glance

| Version | Highlights | Upgrade |
|---|---|---|
| **4.0.0** (latest) | Capture an install (repackager), MSIX packages, Hyper-V next to Windows Sandbox, Test before publish, Blueprints, Package documentation, the Update watch and commands for scripts | Run the 4.0.0 MSI. It replaces any earlier version |
| 3.2.0 | A PackVice menu when you right-click installers, scripts, packages and folders in File Explorer, and a small version chip instead of the big card | |
| 3.1.3 | The MSI editor adds a file, such as a new icon, with Add row, and replaces or saves the file of a row with a click anywhere on it | |
| 3.1.2 | The update to 3.1.1 stopped with code 1603. 3.1.2 installs, and closes a running PackVice first | |
| 3.1.1 | Installing the MSI while PackVice is open closes PackVice first, so the new version is in place at once | |
| 3.1.0 | The Start page shows the installed version and whether an update is out, and PackVice checks for one every time it opens | |
| 3.0.7 | The MSI editor can edit cells again, by typing or with a double-click, and its dialogs and menu fit and follow the theme | |
| 3.0.6 | Installers run again on a double-click: PackVice no longer offers itself as the program for .msi files, and gives .msi and .exe files back to Windows if they open in PackVice | |
| 3.0.5 | Test in Sandbox can wait after the install, so you look around and uninstall with a button, or not uninstall at all | |
| 3.0.4 | Every page shows what it is doing and how it ended: a busy button, the strip, and a result line with a button to go on | |
| 3.0.3 | A winget download that differs from the manifest can be checked and kept, an MSI is no longer wrapped in an MSI, a clearer busy strip and a clearer Activity panel | |
| 3.0.2 | Easier to read in the dark themes, a shorter Test in Sandbox page, and the sandbox now finds what an uninstall leaves behind and helps you fix the uninstall command | |
| 3.0.1 | Wrap EXE in MSI no longer repeats the setup file in the install command, and Test in Sandbox reports a step that stops without a result at once | |
| 3.0.0 | Publish to Intune, Test in Sandbox, Installed apps, Winget lookup, Compare and check for MSI files, PSADT packages and an app library, in the new Vice layout with a sidebar, six themes and a command palette | |
| 0.0.2 | First public preview: Analyze, MSI editor with MST transforms, Build MSI, Script to EXE / MSI, EXE version and icon, Intune package, Sign | |

![PackVice Home in the Vice theme](docs/images/home.png)

## PackVice 4.0.0

25 December 2026.

| | |
|---|---|
| Product code | `{92D4DF7F-D615-49F8-8FF3-7101CC0E7F03}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` (the MSI also installs `PackVice.com`, the console version) |

PackVice 4.0.0 covers the whole life of a package: capture it, build it as MSI or MSIX, test it in Windows Sandbox or Hyper-V, publish only what passed, document it, and keep it up to date in Intune by itself.

### New

- **Capture an install** (under Build). Runs a setup in a clean Windows Sandbox or Hyper-V VM, by hand or silently, compares the machine before and after, and shows the files, registry values, shortcuts and services it found. Noise is left out with the reason shown; untick anything else, keep your own exclusions, and select **Build MSI**, **Build MSIX** or **Save capture** (`.pvcap`).
- **MSIX packages.** Build an MSIX from a capture, open `.msix` and `.appx` files in Analyze, and sign them on the Sign page, with a warning when the publisher does not match the certificate. `makeappx.exe` is used to compress when it is found.
- **Hyper-V next to Windows Sandbox.** Test in Sandbox and Capture an install can run in a Hyper-V VM on this PC: PackVice goes back to your checkpoint, copies the package in with PowerShell Direct, runs the same steps and goes back to the checkpoint afterwards. Set it up in **Settings > Hyper-V**.
- **Test before publish.** Publish to Intune needs a passed test of the exact package: installed, found by the detection rule, uninstalled, and no longer found. Building the same files again keeps the test; any change needs a new one. **Test now** goes to Test in Sandbox and back. The test must have run in the package's context (SYSTEM or user). An allowed override asks first and is recorded. Policy `TestGate`.
- **Blueprints.** Company templates with the name pattern, publisher, links, MSI and PSADT names, Intune defaults, detection preference, output folder, certificate and pilot group. A Blueprint bar on Intune package, Publish to Intune, PSADT package and Build MSI applies one. Shared folders and a forced blueprint by policy.
- **Package documentation.** One HTML document that prints well, and a Markdown file, for a package: source, hash and signature, commands, detection, requirements, the test with leftovers and screenshots, the Intune settings and the history. From the Library, a test result, after a publish, or `doc`.
- **Update watch** (under Intune). Watches library apps in winget or GitHub releases, downloads a new version checked against its hash, builds it with the last settings and the blueprint, tests it, publishes it to a pilot group and after the pilot days to everyone the old app was assigned to. Free and on your own PC; a nightly scheduled task with one click.
- **Commands for scripts.** `PackVice.com` runs `test`, `build`, `package`, `publish`, `doc`, `watch` and `signin` without a window, with exit codes, `--json` and a log that LogVice reads. App sign-in with a certificate or a secret lets a scheduled task publish.

### Changed

- The Library column **Sandbox** is now **Test**, filled from the test records, and the app buttons take three rows.
- Build MSI can now write registry values and services, which Capture an install uses.
- `--version <v>` after a command on the command line is a value, as in `publish --version 2.1`.
- The installer also closes a running `PackVice.com` before it installs.
- New policies: `TestGate`, `DisableHyperV`, `BlueprintFolder`, `Blueprint`, `DisableUpdateWatch`, `DisableAppSignIn` and `AllowUnhashedDownloads`, in the ADMX files.

## PackVice 3.2.0

25 December 2026.

| | |
|---|---|
| Product code | `{750ED98A-7AD6-43C6-A90D-39DD5E09634C}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

PackVice 3.2.0 opens your files from File Explorer straight on the page you want, and gives the top of Home back to your work.

### New

- **Right-click in File Explorer.** A **PackVice** submenu opens the file or folder on the page you choose. On Windows 11 it is under **Show more options** (Shift+F10).
  - `.msi`: Open in the MSI editor, Analyze, Run checks, Make an Intune package, Test in Sandbox
  - `.mst`: Open in the MSI editor
  - `.exe`: Analyze, Wrap in an MSI, Make an Intune package, Test in Sandbox, Edit version and icon, Sign
  - `.ps1`: Make an EXE or MSI, Sign; `.bat`, `.cmd`, `.vbs`: Make an EXE or MSI
  - `.intunewin`: Open in PackVice
  - Folders: Make an Intune package, Build an MSI from this folder
- **The MSI adds the menu for everyone.** The portable `PackVice.exe` adds it for you only, without administrator rights, in the new **Settings > File Explorer**. When you install the MSI after that, the same page offers to remove the menu of the portable copy, so the installed one is used.
- **Wrap in an MSI, Make an Intune package and Test in Sandbox take a setup file** from the menu: the silent switches are guessed as Analyze does. Opening the same file again, for example from Recent, keeps what you typed in the form.
- **A version chip after the name on Home**, for example `3.2.0` with a dot: green when up to date, grey when the last check could not be made, pulsing while it checks, none when the check is off. Point at it for the full line; select it, or press Enter or Space, to open Settings > Updates. When a new version is ready the chip turns pink and a slim bar offers **What's new** and **Update**. Close the bar and it stays closed for that version. This is the same chip as in the other Vice tools.
- **Why a check failed**, on the chip, in Settings > Updates and in About: GitHub asked PackVice to wait (with the time of the next try, shown quietly), the proxy asked for a sign-in, the connection was not trusted, github.com could not be found, GitHub did not answer in time, or a status such as 502 Bad Gateway. Settings > Updates has a Version row, Last tried and the **Details** of the last failed check.
- **Command line: `--to <page> <file or folder>`** opens a file on a given page, as the menu does. `--update <state>` shows the chip in a given state in pictures (`--shot`).

### Changed

- The big version card on Home is gone; the chip and the bar take its place.
- After GitHub asks PackVice to wait, the automatic checks wait until the time GitHub gave and then check once; **Check now** always asks. A wait further away than a day is ignored.
- When **Update**'s second look at GitHub fails, PackVice installs the newer release it already showed (still checked against `SHA256SUMS.txt`), and says why when there is nothing newer to install.
- A check from About, Settings or Help also updates the chip and the bar.
- The installer replaces the old **Open in PackVice** and **Analyze in PackVice** entries with the submenu, also on an upgrade. PackVice still never becomes the program that opens installers: a double-click on an `.msi` or `.exe` runs it.

## PackVice 3.1.3

17 December 2026.

| | |
|---|---|
| Product code | `{25F5D299-D20B-48FC-960C-6263A1D1EAFD}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

### Changed in 3.1.3

- **Add a file to an MSI, such as another icon.** In a table that holds files (Icon, Binary and others with binary data), **Add row** first asks for the file, then shows the row with the name filled in from the file name, made valid for Windows Installer (`Example App.ico` becomes `Example_App.ico`). Change it if you want, and select OK.
- **Replace or save the file of a row from anywhere on the row.** The right-click menu has **Replace the file** and **Save the file as**, and both use the row's data column, also when you clicked the name. A double-click on the data cell replaces the file.

### Fixed in 3.1.3

- **"Choose a cell in a binary column" and "Choose a cell with binary data"** came up as errors when the row of an icon was selected by its name. These are no longer errors: PackVice uses the data column of the row, and says in plain words when a table has no files or a row has no file.

## PackVice 3.1.2

17 December 2026.

| | |
|---|---|
| Product code | `{CE7EC6E0-2B53-4658-9B7C-A1BDD7D89D30}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

### Fixed in 3.1.2

- **The update to 3.1.1 stopped with "Windows Installer stopped with code 1603".** The new step that closes a running PackVice runs in the Windows system folder, but 3.1.1 did not name that folder in its installer, so Windows Installer stopped as soon as the step came up and rolled back. Your installed version stayed as it was. 3.1.2 names the folder, and the build now stops if it is ever missing again. Update from 3.1.0 or earlier straight to 3.1.2.

## PackVice 3.1.1

17 December 2026.

| | |
|---|---|
| Product code | `{A8D9DF3A-C4E8-49CA-AA69-366A64DCF277}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

### Fixed in 3.1.1

- **Installing the MSI did not close an open PackVice.** When you ran `PackVice.msi` (from the download, Intune or Configuration Manager) while PackVice was open, the old PackVice kept running, and Windows replaced `PackVice.exe` only at the next restart. The installer now closes every running PackVice first, also one started as administrator, then installs, like TrackVice, PolicyVice, NotifyVice and PxeVice. Save your work before you run the MSI by hand. A repair does not close it, and PackVice's own update closes PackVice itself first, as before, so nothing is lost there.

## PackVice 3.1.0

17 December 2026.

| | |
|---|---|
| Product code | `{DB69E59C-C212-4C85-9AD8-D691DA96EA2E}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

### New in 3.1.0

- **The version on the Start page.** A card at the top of Home shows the installed version, whether it is the MSI or the exe, and its build date, for example "Installed: 3.1.0 (MSI), 16 December 2026".
- **The answer of the update check on the card, in plain words:** "Checking for updates…", "Up to date, checked at 08:41", "PackVice 3.2.0 is ready" with **Update** and **What's new**, "GitHub could not be reached" with **Check again**, or "Updates are managed by your organization". **Check now** is on the card whenever a check may run.
- The card looks, reads and works the same in every Vice tool.

### Changed in 3.1.0

- **A check every time PackVice opens.** PackVice asks GitHub for the latest release right after the window is shown, in the background, also when an earlier check was recent. Before, the first check came 8 seconds later. While PackVice stays open it still checks every 6 hours.
- **Update looks again on click.** Update on the card or in the Activity panel asks GitHub once more before it downloads, so a release whose files were attached after it was published still installs, and an older answer is not used.
- The same rules as before: only published releases, no pre-releases or drafts; the setting **Check for updates** and the policy `DisableUpdateCheck` stay in charge; no check on the command line, in screenshot runs, as SYSTEM, in Windows PE, during Windows setup or in a task sequence. Nothing about you or the PC is sent.

## PackVice 3.0.7

17 December 2026.

| | |
|---|---|
| Product code | `{DB104446-E7E8-4339-9C38-97E111CA1648}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

### Fixed in 3.0.7

- **The MSI editor could not change cells.** While a job ran, PackVice locked the grid, and a table that was loaded meanwhile stayed locked afterwards. Cells can be changed again: select a cell and type, press F2, or double-click it. Only binary data stays locked; use **Import binary data** in the right-click menu for that.
- **The MSI editor had an empty column on the left** for selecting rows. It is gone; click a row to select it, and Ctrl or Shift to select more.
- **Summary info and Add row** showed text boxes only a few letters wide. The boxes now have room for the whole value.
- **The right-click menu of the MSI editor** follows the theme.

## PackVice 3.0.6

17 December 2026.

| | |
|---|---|
| Product code | `{1BBB2753-9E2F-4FED-8AF1-E4F175110926}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

### Fixed in 3.0.6

- **Installers opened in PackVice instead of running.** The installer registered PackVice in *Open with* for `.msi` and `.mst` files, so Windows could ask "How do you want to open this file?" and make PackVice the default. After that a double-click on an installer opened PackVice. PackVice is now in the right-click menu instead: **Open in PackVice** for `.msi` and `.mst`, and **Analyze in PackVice** for `.exe`. It is no longer offered as the program for these files.
- **Repair at start.** When Windows opens `.msi`, `.exe` or other installer and script files with PackVice, PackVice asks at start to give them back to Windows, and removes that choice for you.

## PackVice 3.0.5

16 December 2026.

| | |
|---|---|
| Product code | `{1B62CAB6-6E2F-4A99-91EA-A2FBC6C1A1AD}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

### Changed in 3.0.5

- **Test in Sandbox**: the **Test the uninstall** box is now a choice, **Uninstall**, in Options and in Settings: **Uninstall right after the install** (as before, the default), **Wait, I uninstall with a button** and **Do not uninstall**.
- **Wait**: the sandbox stays open after the install and the detection, so you can look at the Apps list, the Start menu and the files. The page shows **The app is installed in the sandbox. Look around, then uninstall.** with the uninstall command (from the package, with the silent commands of the new uninstall entries to pick from), **Uninstall now** and **Finish without uninstall**. After an attempt the page shows the exit code, the detection and what is left behind, and **Uninstall again** and **Finish** stay on. Every attempt is kept; the report is about the last one and lists the earlier ones. A closed Windows Sandbox window is noticed and the report ends with a note.
- **Do not uninstall**: the report says the uninstall was not tested, as a note and not a warning.
- The uninstall command of the Chromium browsers (Chrome, Edge, Brave, Vivaldi: `...\Installer\setup.exe --uninstall`) gets `--force-uninstall`, so it runs without asking.

### Fixed in 3.0.5

- Publish to Intune shows the wait for Intune once, under the bar, and no longer a second time in the step row.
- Build MSI (load and save a project) and the MSI editor (Add row, Edit summary, Delete rows) no longer stop the window while they work.
- The busy label of a job that waits for another one on the same page stays with that job.

## PackVice 3.0.4

16 December 2026.

| | |
|---|---|
| Product code | `{D248C036-7194-49F3-95D5-D0985CAD7561}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

### Changed in 3.0.4

- Every page that works in the background shows the **busy strip**: Build MSI, Intune package, Publish to Intune, Sign, Script to EXE, EXE version and icon, Analyze, PSADT package, Winget, Library, Installed apps, Compare and check, MSI editor and Test in Sandbox. It says in plain words what goes on, with the percent where PackVice knows it, and the strip does not flash for a job that is over in a moment.
- The **button that started the job** shows a spinner and its own word while it works (**Building...**, **Downloading...**, **Signing...**, **Publishing...**, **Reading PC-01...**). The other buttons and boxes of the page are off meanwhile, but the page stays readable: text boxes become read-only, and lists and tables can still be read and scrolled.
- A job that ends gives a **result line** under the page head, the same on every page: green with a button to go on (**Open folder**, **Test in Sandbox**, **Publish to Intune**, **Open in Intune**...), amber for a note, or red with the error in plain words and what to do about it (a file in use, no access, a share that cannot be reached, a server that does not answer). **Close** removes it. It replaces the pop-up windows that said "The MSI is ready" and similar.
- **Publish to Intune** says what it waits for, with the time: "Waiting for Intune to prepare the upload - 40 s" and "Intune is processing the file - 1 min 5 s. This can take a few minutes for large apps." The words are in the step list, under the title and in the busy strip, and Cancel is in the strip too.
- **Find the uninstall command** in Build MSI and **Test in Sandbox** show the strip, with Cancel, for as long as Windows Sandbox works, and a result line when it ends.
- Slow work moved off the window thread, so the window does not stop while PackVice reads a share, a big file or another PC: the file sizes and the setup file in Build MSI, adding a folder to Build MSI, the setup file in Intune package, PSADT package, Publish to Intune and Build MSI, the version and PE information in EXE version and icon, opening, saving, applying and exporting in the MSI editor, the .intunewin and the logo in Publish to Intune, the files of a compare, the folder of a library version, the CSV and report exports, and the certificate stores in Sign.
- A second job started on a page while one runs waits for it, and the same job pressed twice runs once.

## PackVice 3.0.3

16 December 2026.

| | |
|---|---|
| Product code | `{3DC836D1-1BC8-459B-AA56-F9C2CA581F88}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

### Changed in 3.0.3

- **Winget** keeps a download whose SHA256 differs from the manifest in a temporary folder instead of deleting it, and checks it: the signature (signer and status) and the product name, version, publisher and product code of the file. Vendors such as Google serve their newest build at a fixed address, so the manifest hash is old as soon as they update. A window shows the expected and the actual hash, the signature, the version in the file against the manifest, and the reason. **Keep the file** is on only for a valid signature (a signer that does not look like the manifest publisher gives a warning). Otherwise only **Delete it** is offered, with the reason. **Open the release page** opens the homepage of the manifest.
- A kept file goes to the download folder under its real name, and the package handed to Build MSI, Intune package, Publish and Test in Sandbox has the version, product code and SHA256 of the file, with a note that it differs from the manifest. The Activity panel logs it.
- The policy `BlockWingetHashMismatch` (DWORD 1) always deletes a download that differs from the manifest. The window then says it is blocked by policy. It is in the ADMX and ADML files, in Settings > Winget and in the policy tables.
- **Winget**: for an installer that is an MSI already (type msi or wix, or a .msi file) **Build MSI** is off with the hint "Already an MSI - use it directly", and **Make an MST** opens the MSI editor with the file. The next steps are listed in the order Intune package, Test in Sandbox, Publish to Intune, PSADT package.
- **Build MSI** does not try to wrap an MSI. When it gets one (from Winget, with Add files and Run selected on install, or in the commands) it shows "This is already an MSI. You do not need to wrap it." with **Test in Sandbox**, **Intune package** and **Make an MST**, instead of an error. An MSI that is not run on install is still an ordinary file of the package. **Test in Sandbox** before a build offers to test the single setup file as it is.
- **Build MSI** from a 32-bit setup sets the architecture to 32-bit. A wrapped EXE still installs to ProgramData.
- The **busy strip** is taller and in the accent colour. It fills when the percent is known and slides when it is not, shows what is going on in words, how long it has gone on (for example 1 min 12 s), a hint when the wait is long, and **Cancel**. A dot in the sidebar row of the page that works pulses, also when another page shows, and the window title says "working". A job that took longer than 3 seconds ends with a short note in the top bar.
- **Test in Sandbox** shows the running step with its seconds ("Running 38 s"), the total time, and hints while Windows Sandbox starts and while an install runs long.
- The **Activity** panel is easy to tell from the page: a stronger border, a shadow above it, a strip with a colour of its own, the title in bold and a little more height. When it is open it can be made taller or lower by dragging its top edge (the grip dots). PackVice remembers the height.

### Fixed in 3.0.3

- Winget: "The download did not match the SHA256 in the manifest. The file was deleted." for apps like Google Chrome, whose installer address always serves the newest build, left no way forward. The file can now be checked and kept.
- Build MSI said "An MSI cannot run another MSI during its own installation" and then "Build the MSI first" for an MSI from Winget.

## PackVice 3.0.2

16 December 2026.

| | |
|---|---|
| Product code | `{ED793713-952F-4FCF-AC33-2632D16FB7EF}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

### Changed in 3.0.2

- **Lists and tables** in every page and theme now have a header in the colour of the theme all the way to the right. The white block after the last column is gone. The last column fills the width, the other columns share it, and the rows are taller with more room around the text.
- **Disabled buttons** are easy to read now: muted text and a clear border in every theme.
- **Test in Sandbox** is shorter. One list shows the steps while the test runs and becomes the report when it ends, with the exit code, the meaning and the seconds. The options are on two lines, and the new uninstall entries and the logs follow directly. A hint under the entries says what to do, and the two buttons turn on when you select an entry. **Test again** runs the same test again.
- **Test in Sandbox** reads the uninstall entries a third time after the uninstall. Entries that the install added and the uninstall did not remove are listed as **Left behind after the uninstall**, and the verdict is **Passed with warnings**. A wrapper that installs another setup is the usual cause, for example an MSI that runs `setup.exe /S` and removes only its own entry. **Passed** now means the uninstall left nothing of the install behind.
- **Fix the uninstall** shows in the report when something is left behind or the package has no uninstall command. It makes a silent uninstall command from the new entry (the quiet uninstall string, the product code of an MSI, or the uninstall string made silent). You can edit it, then **Test again with this uninstall command**, or **Use it in the package**, which hands it back to the page the package came from. For Build MSI the MSI must be built again, and the page says so.
- **Build MSI** has **Find the uninstall command** next to the uninstall command of a wrapped EXE. It installs the setup EXE once in Windows Sandbox, reads the new uninstall entries and fills in the silent uninstall of the main one, with a choice when there are several. When the installer type is known (Inno Setup, NSIS, WiX Burn, Advanced Installer), a first guess is filled in at once and marked as a guess.
- **Build MSI** has **Test in Sandbox**. After a build PackVice asks whether to test the new MSI, and a fix for the uninstall comes back to Build MSI.

### Fixed in 3.0.2

- Header strips of lists were white in the dark themes after the last column, and columns were narrow with most of the width empty.
- Buttons that were turned off were almost invisible in the dark themes.
- Test in Sandbox said **Passed** when the uninstall removed the MSI but left the app that the MSI installed.

## PackVice 3.0.1

16 December 2026.

| | |
|---|---|
| Product code | `{2C82D528-74D3-4860-B806-B93E777E9A3A}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

### Fixed in 3.0.1

- **Wrap EXE in MSI** put the name of the setup file twice in the install command, for example `"[INSTALLDIR]setup.exe" setup.exe /S`. The installer got an argument it did not know, and the MSI failed with error 1722 and exit code 1603. The command now has the setup file once. Rebuild MSIs that you wrapped with 3.0.0.
- **Test in Sandbox** waited for the whole time limit when an install or uninstall step stopped without a result. It now reports the step at once.
- **Test in Sandbox** runs the steps from a local copy inside the sandbox, so the SYSTEM account never needs the shared folders. Each step now writes its own log, `logs\step-install.log` and the others, next to the installer logs.

## PackVice 3.0.0

16 December 2026.

| | |
|---|---|
| Product code | `{255F8BB8-0644-442D-87C2-D17B1E80B15F}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

PackVice 3.0.0 takes a package from the installer to Intune: test it in Windows Sandbox, publish it as a new app, an update or a replacement, and keep it in a library for the next version. PackVice jumps from 0.0.2 to 3.0.0 to line up with the other Vice tools.

**License.** From 3.0.0, PackVice is released under the Vice Tools License instead of the MIT license. It is free to use, also at work and for customers, but the source code may not be copied, changed or shared without permission. PackVice 0.0.2 and earlier releases stay under the MIT license.

### New: Publish to Intune

- **Publish to Intune.** Upload a `.intunewin` to Intune as a Win32 app with Microsoft Graph. Choose **New app**, **Update an app in Intune** or **New app that supersedes an app** (Update or Replace). The upload goes to Azure blob storage in blocks, with progress and Cancel, and is committed when it is complete.
- **Everything of the app on one page.** App information and logo, install and uninstall commands, install behavior, restart behavior, maximum run time, return codes, architectures, minimum Windows version, requirement rules and detection rules (MSI product code, file or folder, registry, PowerShell script).
- **Assignments.** Required, Available or Uninstall for a group, All devices or All users, with exclusions. An update keeps the assignments the app already has.
- **Test detection on this PC.** Runs the detection rules as a script on this PC and says whether the app is detected.
- **If it fails, nothing is left half made.** A failed or cancelled publish offers to delete the app that was made, or to try again.
- **Sign in.** Browser or Device code, with the Microsoft Graph Command Line Tools app by default or an app registration of your own. The permission is `DeviceManagementApps.ReadWrite.All`, plus `GroupMember.Read.All` only when **Look up groups** is on. Stay signed in is protected with DPAPI for your Windows account.

### New: Test, find and keep

- **Test in Sandbox.** Installs the app in Windows Sandbox as SYSTEM and 32-bit like Intune, runs the detection rules, uninstalls it and runs them again. The report gives a verdict, each step with its exit code and meaning, the new uninstall entries, and the logs. **Use as detection rule** and **Use uninstall command** hand a finding back to the package. The package folder is mapped read-only.
- **Open in LogVice.** Opens a log of a Sandbox run in LogVice when it is installed.
- **Installed apps.** Lists the apps of this PC, or of another PC over WMI (with Remote Registry as the fallback), with product code, scope, 32-bit and install date. Each app has a silent uninstall command, a detection rule and **Use in Publish to Intune**. Export the list to CSV.
- **Winget.** Searches the winget catalog on this PC, shows the installers of a version and downloads one into its own folder. A download without a SHA256 in the manifest is refused, and a hash that does not match deletes the file. **Look up by ID** works when the catalog cannot be read.
- **Compare and check.** Compares two MSI files (with an MST each if you like): summary information, tables, rows and cells, with filters and an HTML or CSV report. **Checks** runs 22 checks on one MSI, such as a missing upgrade code, no major upgrade, custom actions that run from a temporary folder, a nested installation, a reboot during install and components without a key path.
- **PSADT package.** Makes a PSAppDeployToolkit 4 folder for an installer: welcome dialog with defer, progress message, install, uninstall and repair commands, and the files. PackVice downloads the toolkit template from its GitHub releases when you ask, checked against its hash, or writes the script only.
- **Library.** Saves an app with its commands, detection rules, requirements and assignments, and every version of it. **New version** picks the new installer, plans the changes (version, commands, product codes, detection rules) and warns about what it cannot change by itself. **Save, build and publish** goes on to Publish to Intune. **Check winget** looks for a newer version. Export and import `.pvapp` files. The folder can be a network share that a team uses together.
- **Handing a package on.** Analyze, Winget, Installed apps, Library, Intune package, Test in Sandbox, PSADT package and Publish to Intune pass the package on to each other with the commands and detection rules filled in.

### New: the app

- **A new layout.** A sidebar with the pages in four groups (Start, Inspect, Build and Intune), a top bar with Back, Forward, Open, a search box and the theme button, an Activity panel at the bottom, and six themes: Light, Dark, Vice, Terminal, Amber and Synthwave.
- **Command palette.** Ctrl+K finds a page, an action of the page you are on, a recent file or a setting by typing, and opens it.
- **Home and Welcome.** Open a file, pick up a recent file again (pin the ones you use often) or start a task from the cards. A first-start window picks a theme and asks about usage data. After an update, Home says what changed.
- **Settings.** Theme, sidebar, start page, default output folder, recent files, updates and privacy, and the settings of Sign in to Intune, Test in Sandbox, PSADT package, Winget and Library, in one place with a search.
- **Updates.** PackVice checks GitHub for a new version, and Install downloads it, checks it against `SHA256SUMS.txt` and installs it in one update window.
- **What's new, Report a problem and Suggest a feature.** The first reads this file. The other two open a GitHub issue or an e-mail that you look through before it leaves.
- **Anonymous usage data** is off until you turn it on. Settings > Privacy shows exactly what would be sent.
- **Policies.** `policy/PackVice.admx` can turn off the update check, usage data, Publish to Intune, Winget, the PSADT download and networking in the sandbox, and can set the sign-in app, the tenant and the library folder.
- **Command line.** `--page`, `--compare`, `--check`, `--theme`, `--fold` and `--size` for one run, and `--shot` with `--scale` and `--select` to draw a window with made-up data into a picture.
- **Open with.** `.pvapp` files open in PackVice, and `.msi`, `.mst` and `.intunewin` files have *Open in PackVice* in *Open with*.

### Changed

- The seven pages of 0.0.2 now sit in the new layout, with the same engines and the same files. Analyze, Build MSI, Intune package and the others have buttons that pass their result on to the new pages.
- The Intune package page also has fields for the install and uninstall commands and a detection rule, filled in from the setup file, so the package can be tested and published.
- Settings are still kept in `HKCU\Software\PackVice`.
- Closing the window asks before you lose unsaved changes in the MSI editor.
- PackVice is now under the Vice Tools License, see above.

### Install

| | |
|---|---|
| Silent install | `msiexec /i PackVice.msi /qn` |
| Uninstall | `msiexec /x <product code> /qn`, with the product code of this version above |
| Detection | MSI product code of this version, above |
| Upgrade | The MSI replaces PackVice 0.0.2 and the old 1.0.0 test build in place. Your settings stay |
| Portable | `PackVice.exe` runs from anywhere and needs no install |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |

- **The old versions are replaced.** The 0.0.2 MSI and the earlier test build numbered 1.0.0 both have the same upgrade code, so the 3.0.0 MSI replaces them and no uninstall is needed.
- **The files are not code signed.** SmartScreen warns on a download, and AppLocker or WDAC need your own certificate. Check a download against `SHA256SUMS.txt`.
- **Needs.** Windows Sandbox for Test in Sandbox (Windows 10 or 11 Pro, Enterprise or Education), and an Intune role and admin consent for Publish to Intune.

## PackVice 0.0.2

The first public preview.

- **Analyze**: installer type, silent install, uninstall and extract commands for EXE installers. Product, upgrade and package codes, install scope, public properties and detection details for MSI files.
- **MSI editor**: edit tables, filter, add and delete rows, import and export tables and binary data, edit summary information. Save to the MSI or as an MST transform. Apply existing transforms.
- **Build MSI**: per-machine MSI from a folder or files, with shortcuts, an icon, upgrade handling and optional install and uninstall commands. Projects saved as `.pvproj`.
- **Script to EXE / MSI**: `.ps1`, `.cmd`, `.bat`, `.vbs`, `.js`, `.wsf` and `.py` scripts as an EXE with version info and icon, or as an MSI.
- **EXE version and icon**: replace version information and the main icon.
- **Intune package**: create and extract `.intunewin` files.
- **Sign**: sign files with a certificate from the store or a `.pfx` file, and check signatures.
- Installer with a Start menu shortcut, an icon for `.pvproj` files, and Open with for `.msi`, `.mst` and `.intunewin` files.

The earlier test build was numbered 1.0.0. Uninstall it before you install 0.0.2.

## Install and upgrade

PackVice needs Windows 10, Windows 11 or Windows Server 2016 or later. It runs on the .NET Framework 4.5 or later that comes with Windows.

| Package | How to upgrade from an earlier version |
|---|---|
| PackVice.msi | Run the 4.0.0 MSI. It replaces 3.0.0, 0.0.2 and the 1.0.0 test build in place, with no uninstall needed |
| PackVice.exe (portable) | Use the new PackVice.exe. Your settings stay |

| MSI setting | Value |
|---|---|
| Install command | `msiexec /i PackVice.msi /qn` |
| Uninstall command | `msiexec /x {92D4DF7F-D615-49F8-8FF3-7101CC0E7F03} /qn` |
| Product code (4.0.0) | `{92D4DF7F-D615-49F8-8FF3-7101CC0E7F03}` |
| Product code (3.2.0) | `{750ED98A-7AD6-43C6-A90D-39DD5E09634C}` |
| Product code (3.1.3) | `{25F5D299-D20B-48FC-960C-6263A1D1EAFD}` |
| Product code (3.1.2) | `{CE7EC6E0-2B53-4658-9B7C-A1BDD7D89D30}` |
| Product code (3.1.1) | `{A8D9DF3A-C4E8-49CA-AA69-366A64DCF277}` |
| Product code (3.1.0) | `{DB69E59C-C212-4C85-9AD8-D691DA96EA2E}` |
| Product code (3.0.7) | `{DB104446-E7E8-4339-9C38-97E111CA1648}` |
| Product code (3.0.6) | `{1BBB2753-9E2F-4FED-8AF1-E4F175110926}` |
| Product code (3.0.5) | `{1B62CAB6-6E2F-4A99-91EA-A2FBC6C1A1AD}` |
| Product code (3.0.4) | `{D248C036-7194-49F3-95D5-D0985CAD7561}` |
| Product code (3.0.3) | `{3DC836D1-1BC8-459B-AA56-F9C2CA581F88}` |
| Product code (3.0.2) | `{ED793713-952F-4FCF-AC33-2632D16FB7EF}` |
| Product code (3.0.1) | `{2C82D528-74D3-4860-B806-B93E777E9A3A}` |
| Product code (3.0.0) | `{255F8BB8-0644-442D-87C2-D17B1E80B15F}` |
| Product code (0.0.2) | `{BD186A9A-6FF3-45B9-8012-CDE80918EB50}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (the same for every version) |

In Intune or Configuration Manager, add 4.0.0 as a new app that supersedes the earlier version and detects the new product code. Devices then upgrade without an uninstall step.
