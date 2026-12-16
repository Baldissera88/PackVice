# Changelog

All versions of PackVice, newest first.

### At a glance

| Version | Highlights | Upgrade |
|---|---|---|
| **3.0.1** (latest) | Wrap EXE in MSI no longer repeats the setup file in the install command, and Test in Sandbox reports a step that stops without a result at once | Run the 3.0.1 MSI. It replaces 3.0.0, 0.0.2 and the 1.0.0 test build |
| 3.0.0 | Publish to Intune, Test in Sandbox, Installed apps, Winget lookup, Compare and check for MSI files, PSADT packages and an app library, in the new Vice layout with a sidebar, six themes and a command palette | |
| 0.0.2 | First public preview: Analyze, MSI editor with MST transforms, Build MSI, Script to EXE / MSI, EXE version and icon, Intune package, Sign | |

![PackVice Home in the Vice theme](docs/images/home.png)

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
| PackVice.msi | Run the 3.0.1 MSI. It replaces 3.0.0, 0.0.2 and the 1.0.0 test build in place, with no uninstall needed |
| PackVice.exe (portable) | Use the new PackVice.exe. Your settings stay |

| MSI setting | Value |
|---|---|
| Install command | `msiexec /i PackVice.msi /qn` |
| Uninstall command | `msiexec /x {2C82D528-74D3-4860-B806-B93E777E9A3A} /qn` |
| Product code (3.0.1) | `{2C82D528-74D3-4860-B806-B93E777E9A3A}` |
| Product code (3.0.0) | `{255F8BB8-0644-442D-87C2-D17B1E80B15F}` |
| Product code (0.0.2) | `{BD186A9A-6FF3-45B9-8012-CDE80918EB50}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (the same for every version) |

In Intune or Configuration Manager, add 3.0.1 as a new app that supersedes the earlier version and detects the new product code. Devices then upgrade without an uninstall step.
