<h1 align="center">PackVice</h1>

<p align="center">
  A packaging tool for Windows admins: analyze installers, edit and build MSI files, test in Windows Sandbox and publish to Intune.
</p>

<p align="center">
  <img alt="Version 4.0.0" src="https://img.shields.io/badge/version-4.0.0-005fb8">
  <a href="../../actions/workflows/build.yml"><img alt="Build" src="../../actions/workflows/build.yml/badge.svg"></a>
  <img alt="Windows 10, 11 and Server 2016 or later" src="https://img.shields.io/badge/Windows-10%20%7C%2011%20%7C%20Server%202016%2B-0078d4">
  <img alt=".NET Framework 4.5 or later, included in Windows" src="https://img.shields.io/badge/.NET%20Framework-4.5%2B%20(in%20Windows)-512bd4">
  <img alt="No dependencies" src="https://img.shields.io/badge/dependencies-none-0f7b0f">
  <a href="LICENSE"><img alt="Vice Tools License" src="https://img.shields.io/badge/license-Vice%20Tools%20License-6b4fbb"></a>
</p>

<p align="center">
  <a href="../../releases/latest"><img alt="Download the latest PackVice" src="https://img.shields.io/badge/Download-PackVice.msi%20%7C%20PackVice.exe-ff4fa3?style=for-the-badge"></a>
</p>

<p align="center">
  <img alt="PackVice Home with the version chip, the recent files and the pages" src="docs/images/home.png" width="900">
</p>

PackVice is for endpoint admins who package apps for Intune and Configuration Manager. It reads an installer and tells you how to install it silently, edits MSI files like Orca, builds clean MSI packages, wraps EXE files and scripts, makes `.intunewin` files, tests the install in Windows Sandbox and publishes the app to Intune. It is one portable `PackVice.exe`, it needs no extra software, and it is free to use.

<table>
  <tr>
    <td width="50%"><a href="docs/GUIDE.md#test-in-windows-sandbox"><img alt="Test in Sandbox with the result of a run" src="docs/images/sandbox.png"></a><br><b>Test in Sandbox</b>: install and uninstall in Windows Sandbox as SYSTEM, like Intune does</td>
    <td width="50%"><a href="docs/GUIDE.md#publish-to-intune"><img alt="Publish to Intune with the package, the program and the detection rules" src="docs/images/publish.png"></a><br><b>Publish to Intune</b>: upload a Win32 app with its commands, detection rules and assignments</td>
  </tr>
  <tr>
    <td width="50%"><img alt="The MSI editor with the Property table" src="docs/images/msi-editor.png"><br><b>MSI editor</b>: edit tables like Orca, add files such as icons, save as MSI or MST</td>
    <td width="50%"><img alt="The winget catalog with the installers of one version" src="docs/images/winget.png"><br><b>Winget</b>: find an app, download its installer checked against the manifest hash</td>
  </tr>
</table>

## What's new in 4.0

See the [changelog](CHANGELOG.md) for every detail.

- **Capture an install.** Run a setup in a clean Windows Sandbox or Hyper-V VM, review what it changed, and build a clean MSI or MSIX from it.
- **MSIX packages.** Build, open and sign MSIX files.
- **Hyper-V next to Windows Sandbox** for tests and captures, back to your checkpoint every time.
- **Test before publish.** Only a package that passed a test (install, detect, uninstall, gone) is published, in the window, from scripts and from the update watch.
- **Blueprints.** Company templates for names, publisher, Intune defaults and more, applied with one click.
- **Package documentation.** One printable document per package, with the test result.
- **Update watch.** New versions from winget or GitHub are downloaded, checked, built, tested and published to a pilot group, then to everyone, on your own PC.
- **Commands for scripts.** `PackVice.com test|build|package|publish|doc|watch|signin`, with exit codes and JSON.

<details>
<summary><b>What came in 3.2</b></summary>

- A **PackVice** submenu in File Explorer for installers, scripts, packages and folders.
- A small version chip on Home and a slim bar when a new version is ready.
- Why an update check failed, in a few words.

</details>

<details>
<summary><b>What came in 3.1</b></summary>

- The installed version and the update check on Home, and a check every time PackVice opens. Update asks GitHub once more before it installs.
- The MSI closes a running PackVice before it installs.
- Add files in the MSI editor, such as another icon, and replace or save the file of a row from anywhere on the row.

</details>

<details>
<summary><b>What came in 3.0.0</b></summary>

PackVice 3.0.0 adds the steps after the package: test it, publish it and keep it. The pages of 0.0.2 are still there, in a new layout. See the [changelog](CHANGELOG.md) for every detail.

- **[Publish to Intune](docs/GUIDE.md#publish-to-intune).** Upload a `.intunewin` as a new Win32 app, as an update of an app that is in Intune, or as a new app that supersedes another. Set the commands, return codes, requirements, detection rules and assignments first.
- **[Test in Sandbox](docs/GUIDE.md#test-in-windows-sandbox).** Install and uninstall the app in Windows Sandbox, as SYSTEM and 32-bit like Intune does, and see the exit codes, the detection result, the new uninstall entries, what the uninstall left behind and the logs.
- **[Library](docs/GUIDE.md#library-and-new-version).** Save an app once, with its commands and detection rules. For the next version, **New version** plans the changes and builds or publishes the update.
- **[Winget](docs/GUIDE.md#find-an-app-in-winget).** Find an app in the winget catalog, download its installer checked against the hash in the manifest, and hand it on to the other pages.
- **[Compare and check](docs/GUIDE.md#check-and-compare-msi-files).** Compare two MSI files table by table, or run 22 deployment checks on one.
- **[PSADT package](docs/GUIDE.md#psadt-package).** Make a PowerShell App Deployment Toolkit folder for an app.
- **[Installed apps](docs/GUIDE.md#installed-apps).** List the apps of this PC or another one, with the silent uninstall command and a detection rule for each.
- **A new layout.** A sidebar with the pages in four groups, a top bar with Back, Forward and Open, an Activity panel, six themes and a command palette (Ctrl+K).
- **Updates in one window, Report a problem and anonymous usage data** (off until you turn it on), like the other Vice tools.
- **Policies.** An ADMX template can turn off the update check, usage data, Publish to Intune, Winget and the PSADT download, and can set the sign-in app, the tenant and the library folder.
- **The Vice Tools License.** From 3.0.0, PackVice is released under the [Vice Tools License](LICENSE) instead of the MIT license. Free to use, also at work and for customers. Earlier releases stay under the MIT license.

PackVice jumps from 0.0.2 to 3.0.0 to line up with the other Vice tools.

</details>

## Download and install

Get the latest version from [Releases](../../releases/latest). Pick the package that suits you:

| Package | Use it when |
|---|---|
| `PackVice.msi` | You install on one or many PCs, with Intune or Configuration Manager. Installs per machine into `C:\Program Files\PackVice`, adds a Start menu shortcut and an icon for `.pvproj` files, and makes `.pvproj` and `.pvapp` files open with PackVice. Adds a **PackVice** submenu to the right-click menu of `.msi`, `.mst`, `.exe`, scripts, `.intunewin` files and folders, and `.intunewin` files get PackVice in *Open with*. PackVice never becomes the program that opens installers |
| `PackVice.exe` | You want a portable tool on a USB stick or a share. No install needed |
| `SHA256SUMS.txt` | Checksums of the exe and the MSI, to check a download |

Silent install: `msiexec /i PackVice.msi /qn`. The installer closes a running PackVice first, so an open window is closed without saving.

The MSI replaces PackVice 0.0.2 and the old 1.0.0 test build in place, with no uninstall needed. Your settings stay.

With winget, once the package is in the winget repository: `winget install DanielBaldissera.PackVice`.

The files are not code signed, so SmartScreen warns on the first start. Select **More info** and **Run anyway**.

Each release has `SHA256SUMS.txt` next to the files. Check a download against it:

```powershell
(Get-FileHash .\PackVice.msi -Algorithm SHA256).Hash   # compare with the line for PackVice.msi in SHA256SUMS.txt
```

## Requirements

- Windows 10, Windows 11 or Windows Server 2016 or later
- .NET Framework 4.5 or later, which every supported Windows version includes. Nothing extra to install
- **Test in Sandbox**: Windows 10 or 11 Pro, Enterprise or Education, with Windows Sandbox turned on and virtualization enabled in the firmware (and nested virtualization in a virtual machine)
- **Publish to Intune**: a work account with an Intune role that can create and assign apps, and admin consent for one Microsoft Graph permission, see [Publish to Intune](#publish-to-intune)

PackVice uses only what ships with Windows: the Windows Installer API, `makecab.exe`, the .NET C# compiler and Windows PowerShell.

## The pages

Select a page in the sidebar, press Alt+1 to Alt+9 for the first nine, or press Ctrl+K and type. You can also drop a file or folder anywhere in the window, and PackVice opens it on the right page: an MSI or MST in the **MSI editor**, an `.intunewin` in **Intune package**, a script in **Script to EXE / MSI**, a `.pvproj` or a folder in **Build MSI**, a `.pvapp` in **Library**, and anything else in **Analyze**.

### Start

| Page | What it does |
|---|---|
| **Home** | Open a file, pick up a recent file again (pin the ones you use often) or start a task from the cards. After an update it says what changed |
| **Library** | The apps you saved, with their versions, commands and detection rules. **New version** plans an update and can build and publish it. Export and import `.pvapp` files, and share the folder with your team |

![The Library with an app and its versions](docs/images/library.png)

### Inspect

| Page | What it does |
|---|---|
| **Analyze** | Reads an EXE or MSI. Shows the installer type (Inno Setup, NSIS, InstallShield, WiX Burn, Advanced Installer, Squirrel, self-extracting archives), silent install and uninstall commands, MSI product and upgrade codes, install scope, public properties and detection details. Opens MSIX and APPX packages too |
| **Installed apps** | Lists the apps installed on this PC or another one from the uninstall keys. Shows the product code, the silent uninstall command and a detection rule for each, and exports the list to CSV |
| **Winget** | Searches the winget catalog, shows the installers of a version and downloads one, checked against the hash in the manifest. Builds an app package from it |
| **MSI editor** | Opens an MSI like Orca. Edit cells, add and delete rows, filter, import and export tables as `.idt`, add, replace and save files such as icons, edit summary information. Save to the MSI, or save your changes as an MST and leave the MSI untouched |
| **Compare and check** | Compares two MSI files table by table, row by row and cell by cell. Runs 22 checks on one MSI for things that go wrong in deployment. Exports an HTML or CSV report |

![Installed apps of this PC with the details of one app](docs/images/installed-apps.png)

![The winget catalog with the installers of one version](docs/images/winget.png)

![The MSI editor with the Property table](docs/images/msi-editor.png)

![Two MSI files compared, with the changed rows of one table](docs/images/msi-compare.png)

### Build

| Page | What it does |
|---|---|
| **Build MSI** | Builds a per-machine MSI from a folder or files. Sets product details, shortcuts, an icon, and optional install and uninstall commands that run as SYSTEM. Use it to wrap a setup EXE or a script in an MSI. Also writes registry values and services. Older versions are removed on upgrade and downgrades are blocked |
| **Capture an install** | Runs a setup in a clean Windows Sandbox or Hyper-V VM, by hand or silently, and shows the files, registry values, shortcuts and services it changed. Untick what does not belong and build an MSI or an MSIX, or save the capture |
| **Script to EXE / MSI** | Wraps a `.ps1`, `.cmd`, `.bat`, `.vbs`, `.js`, `.wsf` or `.py` script in an EXE with your version info and icon, or sends it to Build MSI |
| **EXE version and icon** | Replaces the version information and main icon of an EXE or DLL |
| **PSADT package** | Makes a PowerShell App Deployment Toolkit folder for an app, with the welcome dialog, the install, uninstall and repair commands |
| **Sign** | Signs EXE, DLL, MSI, MST, MSIX and script files with a certificate from your store or a `.pfx` file, with a timestamp. Checks existing signatures |

![Build MSI with the product details and the commands](docs/images/build-msi.png)

### Intune

| Page | What it does |
|---|---|
| **Intune package** | Creates `.intunewin` files in the format of the Microsoft Win32 Content Prep Tool, and extracts existing ones. Shows install, uninstall and detection details for the Intune app |
| **Test in Sandbox** | Installs the app in Windows Sandbox, checks that the detection rules find it, uninstalls it and checks that they no longer do. Reports exit codes, new uninstall entries, what the uninstall left behind and logs, and suggests a silent uninstall command to fix it. Hands a detection rule or an uninstall command back to the package. Runs in a Hyper-V VM too, and keeps the result for Test before publish |
| **Publish to Intune** | Uploads the package to Intune as a new app, an update of an app, or a new app that supersedes another. Optional assignments. Needs a passed test of the exact package, and applies a blueprint with one click |
| **Update watch** | Watches library apps in winget or GitHub, and builds, tests and publishes a new version to a pilot group, then to everyone, by hand or every night |

![Test in Sandbox with the result of a run](docs/images/sandbox.png)

![Publish to Intune with the package, the program and the detection rules](docs/images/publish.png)

The pages hand a package to each other. For example, select **Test in Sandbox** on the Winget page after a download, and the commands and detection rule are already filled in.

## Publish to Intune

Publish to Intune creates a Win32 app in your Intune tenant with Microsoft Graph, uploads the `.intunewin` to Azure blob storage with the upload link Intune gives, and commits it. What you publish is the only thing that goes to Microsoft.

**Sign in.** PackVice opens the Microsoft sign-in page in your browser. **Device code** is the other method, for a PC without a browser or a proxy that blocks local sign-in. By default PackVice signs in with the **Microsoft Graph Command Line Tools** app, the app that Microsoft Graph PowerShell uses (client ID `14d82eec-204b-4c2f-b7e8-296a70dab67e`).

| Permission | Type | Needed for |
|---|---|---|
| `DeviceManagementApps.ReadWrite.All` | Delegated | Always. Creates, updates and assigns Win32 apps and lists the apps in Intune. Needs admin consent for the app |
| `GroupMember.Read.All` | Delegated | Only when **Look up groups** is turned on in Settings. Lets you search Entra groups by name when you assign an app. Off by default: you paste the group ID instead |

The account also needs an Intune role that can create and assign apps, such as Intune Administrator or Application Manager. Some tenants do not allow the Graph Command Line Tools app. Then use your own app registration:

1. Register an app in Microsoft Entra ID as a public client with the redirect address `http://localhost` (platform *Mobile and desktop applications*), and turn on **Allow public client flows** if you want to use Device code.
2. Add the delegated permission `DeviceManagementApps.ReadWrite.All`, and `GroupMember.Read.All` if you use Look up groups, and grant admin consent.
3. In PackVice, open Settings > **Sign in to Intune** and enter the client ID and, if you want, the tenant. Or set the policies `GraphClientId` and `GraphTenant`.

**Stay signed in** keeps the sign-in on this PC, protected for your Windows account with DPAPI. Turn it off on a shared PC. The [guide](docs/GUIDE.md#publish-to-intune) goes through the page, and [Troubleshooting](docs/GUIDE.md#troubleshooting) has the sign-in errors.

## Quick start

1. **Open a file.** Press Ctrl+O, or drop a setup EXE or an MSI on the window. **Analyze** shows the installer type and the silent install and uninstall commands.
2. **Package it.** For an MSI, make a transform in the **MSI editor** if you need one. For an EXE, wrap it with **Build MSI**, or go straight to **Intune package**.
3. **Test it.** Select **Test in Sandbox**. PackVice installs the app, runs the detection rules, uninstalls it and shows what happened.
4. **Publish it.** Select **Publish to Intune**, sign in, check the app information and the detection rule, and select **Publish**.
5. **Keep it.** Select **Save to library**. Next time, **New version** starts from what you saved.

## Things to know

- **MST transforms** hold table changes only. Summary information changes are not carried by an MST.
- **Upgrade code**: keep the same one for every version of a product you build. Save the project (`.pvproj`) to keep it, and raise the version before you build an update.
- **Wrapping an EXE in an MSI**: add the vendor's silent uninstall command, or removing the MSI leaves the app installed. An MSI cannot run another MSI during its own installation, so use an MST for those.
- **Script EXEs** store the script as is. It is extracted to a temporary folder at run time, so it is not hidden or protected. `.py` scripts need Python on the target device.
- **Editing a signed file** removes its signature. Sign it again afterwards.
- **Setup EXEs with appended data** (most installers): Windows may drop that data when it rewrites resources. PackVice warns about this. Test the result or work on a copy.
- **Built EXE and MSI files are unsigned** until you sign them. SmartScreen warns on unsigned downloads, and AppLocker or WDAC need a signature you trust.
- **The detection rule is yours to check.** Intune apps without a correct detection rule install again and again, or show as failed. Use **Test in Sandbox** or **Test detection on this PC** before you publish.

## Deploy, updates and policies

| Setting | Value |
|---|---|
| Install command | `msiexec /i PackVice.msi /qn` |
| Uninstall command | `msiexec /x {92D4DF7F-D615-49F8-8FF3-7101CC0E7F03} /qn` |
| Detection | MSI product code `{92D4DF7F-D615-49F8-8FF3-7101CC0E7F03}` (version 4.0.0) |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (the same for every version) |

Each new version has a new product code, listed in the [changelog](CHANGELOG.md) and in the release notes. To deploy a new version with Intune or Configuration Manager, add it as a new app that supersedes the earlier one and detects the new product code.

At every start, and then every 6 hours while it is open, PackVice asks GitHub for its latest release. When it is newer, Home and the Activity panel say so, with **Install**. PackVice downloads the files, checks them against the release's `SHA256SUMS.txt` and installs them in one window that shows each step. It never checks or installs while it runs as SYSTEM, in Windows PE or while a task sequence runs.

Policy values, set with the administrative template in [`policy/`](policy) (`PackVice.admx` and `en-US/PackVice.adml`), turn features off for everyone or fix a value. They are machine policies under `HKLM\SOFTWARE\Policies\PackVice`:

| Value | Type | Data | What it does |
|---|---|---|---|
| `DisableUpdateCheck` | DWORD | `1` | Turns off the update check and the update note |
| `DisableUsageData` | DWORD | `1` | Turns off anonymous usage data and the question about it |
| `DisableGraphSignIn` | DWORD | `1` | Turns off Publish to Intune: no sign-in, and the page is not in the sidebar |
| `GraphClientId` | String | A client ID | Not a switch: the app registration the sign-in uses, instead of the default |
| `GraphTenant` | String | A tenant ID or domain | Not a switch: the tenant the sign-in uses |
| `DisableWinget` | DWORD | `1` | Turns off the Winget page and every call to the winget catalog |
| `DisablePsadtDownload` | DWORD | `1` | Never downloads the PSADT toolkit. The page only writes the script |
| `LibraryFolder` | String | A folder or share | Not a switch: fixes the library folder for everyone |
| `DisableSandboxNetworking` | DWORD | `1` | Starts Windows Sandbox always without networking |
| `BlockWingetHashMismatch` | DWORD | `1` | A winget download that differs from the manifest is always deleted, never kept |

## Privacy

PackVice works on your computer and sends nothing to the author unless you turn on usage data. It writes its settings in `HKEY_CURRENT_USER\Software\PackVice` and keeps its other files under `%LOCALAPPDATA%\PackVice` and in the library folder. [PRIVACY.md](PRIVACY.md) lists every place it connects to and every file it keeps.

- **Updates.** At every start and every 6 hours, PackVice asks `api.github.com` for the latest release of this repository. Turn it off under Settings > Updates, or with `DisableUpdateCheck`.
- **Anonymous usage data.** Off until you turn it on. Then, once a day, PackVice sends the version, the Windows build, which pages and features you used and how often, and the type of a crash, with a random install ID. Never paths, file names, app, tenant or group names, or names of computers, users or domains. Settings > Privacy shows the exact text before anything is sent. Turn it off there, or for everyone with `DisableUsageData`.
- **Publish to Intune.** Only after you sign in, and only what you publish goes to Microsoft Graph and to Azure blob storage.
- **Winget and PSADT.** Only when you use them: lookups and downloads from GitHub, the winget catalog and the vendor's own download address, checked against a hash.
- **Report a problem** and **Suggest a feature** show exactly what goes along before anything leaves, and you send it yourself.

## Command line

```
PackVice.exe [file or folder]
  --page <id>                 Open a page
  --compare <a.msi> <b.msi>   Open Compare and check with two files
  --check <file.msi>          Open Compare and check on the Checks tab
  --theme <name>              Light, Dark, Vice, Terminal, Amber or Synthwave, for this run only
  --fold                      Start with the sidebar folded, for this run only
  --size <width>x<height>     Window size, for this run only
  --shot <file.png>           Draw the window with made-up data into a picture and exit
  --scale <percent>           The display scale of a picture, such as 150
  --select <text>             What a picture shows when a page has more than one state
  --                          The rest are file names, also one that starts with --
```

`PackVice.com`, installed next to `PackVice.exe`, runs commands without a window, for scripts, scheduled tasks and pipelines:

```
PackVice test --app "Example Notes" --env hyperv
PackVice build msi --capture ExampleNotes.pvcap
PackVice publish --app "Example Notes" --mode supersede --json
PackVice watch install-task --at 03:00
```

Exit codes: 0 done, 1 failed, 2 wrong use, 3 blocked by the test gate, 4 sign-in needed, 5 no test environment, 6 cancelled. See the [guide](docs/GUIDE.md#commands-for-scripts-and-scheduled-tasks).

Page IDs: `home`, `library`, `analyze`, `installed-apps`, `winget`, `msi-editor`, `msi-compare`, `build-msi`, `script`, `exe-resources`, `psadt`, `sign`, `intune-package`, `sandbox`, `publish` and `settings`. A file or folder on the command line opens on its page, like a drop. A page ID can also be written without hyphens (`msicompare`). An option or page ID that PackVice does not know is ignored, and the Activity panel says so. A `--shot` run with an unknown page ID prints it and exits with code 2. A `--shot` run changes no setting.

## Settings

Settings are stored per user in `HKEY_CURRENT_USER\Software\PackVice`. **Settings > Privacy > Reset all settings** puts back every default. Temporary working files go in `%TEMP%\PackVice` and are removed after use. See the [guide](docs/GUIDE.md#settings-and-policies).

![Settings with the Appearance page](docs/images/settings.png)

## Building

PackVice is plain C# 5 and Windows Forms, with no NuGet packages.

**On Windows**, with the compiler that ships with .NET Framework:

```powershell
.\build.ps1          # PackVice.exe
.\build.ps1 -Msi     # also PackVice.msi, needs WiX Toolset 3
```

**On Linux or macOS**, with Mono and msitools:

```sh
./build.sh           # PackVice.exe
./package.sh         # PackVice.exe and PackVice.msi, needs msitools
./tests/run.sh       # the tests
```

The tests run the engines (MSI, MST, `.intunewin`, the Graph calls, the publish flow, the winget index, the library and more) on Linux with fake services. The pages themselves are checked by hand on Windows. [docs/RELEASE.md](docs/RELEASE.md) describes how a release is made, and the [roadmap](ROADMAP.md) what comes next.

| Path | Contents |
|---|---|
| `src/Native.cs`, `src/MsiDb.cs`, `src/MsiBuilder.cs` | Windows Installer and resource API, MSI database, transforms and the MSI builder |
| `src/Analyzer.cs`, `src/UninstallGuess.cs`, `src/PackageGuess.cs` | PE reader, installer detection, silent switches and the package a file suggests |
| `src/MsiCompare.cs`, `src/MsiChecks.cs`, `src/MsiReport.cs` | Compare two MSI files, the 22 checks and the reports |
| `src/IntuneWin.cs`, `src/IntuneWinFile.cs` | `.intunewin` create, extract and read |
| `src/Account.cs`, `src/BrowserSignIn.cs`, `src/Graph.cs` | Sign-in to Microsoft Entra ID and Microsoft Graph |
| `src/IntuneAppJson.cs`, `src/IntuneApps.cs`, `src/IntunePublisher.cs`, `src/DetectionScript.cs` | The Win32 app in Graph, the upload and the detection test |
| `src/Sandbox*.cs` | Windows Sandbox: the `.wsb` file, the scripts that run inside it, and the report |
| `src/Winget*.cs`, `src/SqliteReader.cs` | The winget index, manifests and downloads |
| `src/Psadt*.cs` | The PSADT script and toolkit download |
| `src/InstalledApps.cs`, `src/RegReaders.cs`, `src/RemoteLogin.cs` | Installed apps on this PC and on another one |
| `src/Library*.cs`, `src/NewVersionPlanner.cs` | The library and New version |
| `src/ScriptCompiler.cs`, `src/ExeResources.cs`, `src/Signer.cs` | Script to EXE, version and icon, signing |
| `src/Net.*.cs`, `src/NetSafety.cs`, `src/Telemetry.cs`, `src/Feedback.cs` | Downloads and updates, usage data, Report a problem |
| `src/Palettes.cs`, `src/Ui.*.cs` | The themes, the window and the pages |
| `PackVice.wxs` | WiX source for the MSI |
| `tests/` | The test harness and its fixtures |
| `policy/` | Administrative template (ADMX) for Intune and Group Policy |
| `winget/` | Script that writes the winget manifests for a release |
| `bump.sh`, `bump.ps1` | Set a new version, see [docs/RELEASE.md](docs/RELEASE.md) |
| `sums.sh`, `release-check.sh` | Write `SHA256SUMS.txt`, and check a release before it is published |
| `docs/` | The [guide](docs/GUIDE.md), [release steps](docs/RELEASE.md) and [testing checklist](docs/TESTING.md) |

## Changelog

See [CHANGELOG.md](CHANGELOG.md) for every version.

## Contributing

Bug reports, installers that Analyze does not recognise, and ideas are welcome in [Issues](../../issues). Remove computer names, user names, tenant names and other private data before you attach anything. Code changes are not taken as pull requests; describe the change in an issue instead.

## License

PackVice is free to use, also at work and for customers, under the [Vice Tools License](LICENSE). The source code is public so you can see what PackVice does, but it may not be copied, changed or shared without permission. Versions up to 0.0.2 keep the MIT license they were released with.

PSAppDeployToolkit is a separate project under the LGPL-3.0 license. PackVice downloads it from its GitHub releases when you ask, and does not change it.

For other uses or questions, write to [dbal.itx@gmail.com](mailto:dbal.itx@gmail.com).

## Author

Developed by **Daniel L. Baldissera**.
